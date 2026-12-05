using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Matches;
using Atilen.Domain.Passes;
using Atilen.Domain.Teams;

namespace Atilen.Application.Passes;

public sealed record PayoutOnboardingLink(string AccountId, string Url);

public sealed record PayoutAccountState(PayoutAccountStatus Status, string? BankLast4);

public sealed record PayoutOrder(Guid PayoutId, string AccountId, int AmountCents, string Currency, string Description);

public sealed record PayoutSendResult(bool Accepted, string? Reference, DateTimeOffset? ExpectedArrivalAt, string? Error)
{
    public static PayoutSendResult Sent(string reference, DateTimeOffset? expectedArrivalAt) => new(true, reference, expectedArrivalAt, null);

    public static PayoutSendResult Rejected(string error) => new(false, null, null, error);
}

public enum PayoutProgress
{
    InTransit = 1,
    Paid = 2,
    Failed = 3,
}

public sealed record PayoutState(PayoutProgress Progress, string? FailureReason);

// Pasarela que guarda la cuenta de cobro de cada club y le manda lo que ha ganado con los pases. La de verdad será Stripe
// Connect (una cuenta Express por club, con el alta y la cuenta bancaria en la propia Stripe); mientras tanto, una simulada
// que hace lo mismo sin mover dinero. Un fallo de conexión se lanza como excepción (se reintenta); un rechazo de la
// pasarela vuelve como resultado (el cobro falla y el importe vuelve al saldo).
public interface IClubPayoutProvider
{
    string Name { get; }

    bool Simulated { get; }

    // Abre (o retoma) el alta de la cuenta de cobro del club; `returnPath` es la página de la app a la que vuelve al acabar.
    Task<PayoutOnboardingLink> StartOnboardingAsync(Guid clubId, string? accountId, string returnPath, CancellationToken cancellationToken);

    Task<PayoutAccountState> GetAccountAsync(string accountId, CancellationToken cancellationToken);

    // Repetirlo con el mismo PayoutId devuelve el mismo envío: nunca paga dos veces.
    Task<PayoutSendResult> SendAsync(PayoutOrder order, CancellationToken cancellationToken);

    Task<PayoutState> GetPayoutAsync(string accountId, string reference, DateTimeOffset? expectedArrivalAt, CancellationToken cancellationToken);
}

public sealed record PayoutAccountDto(
    PayoutAccountStatus Status,
    [property: Description("Últimos cuatro dígitos de la cuenta bancaria, para reconocerla; el número entero solo lo tiene la pasarela.")]
    string? BankLast4,
    DateTimeOffset? ActivatedAt);

public sealed record ClubPayoutDto(
    Guid Id,
    int AmountCents,
    string Currency,
    [property: Description("Requested (pedido a la pasarela), InTransit (de camino al banco), Paid (llegó) o Failed (volvió al saldo).")]
    ClubPayoutStatus Status,
    [property: Description("Lo mandó la app sola porque el saldo llevaba demasiado tiempo sin cobrarse.")]
    bool Automatic,
    string? BankLast4,
    string RequestedBy,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ExpectedArrivalAt,
    DateTimeOffset? PaidAt,
    DateTimeOffset? FailedAt,
    string? FailureReason);

public sealed record PassMovementDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    [property: Description("Sale (venta de un pase), Payout (cobro a la cuenta del club) o PayoutReturned (cobro que volvió al saldo).")]
    PassTransactionKind Kind,
    string Description,
    [property: Description("El comprador en una venta; quien pidió el cobro (null si lo mandó la app sola).")]
    string? Actor,
    int GrossCents,
    [property: Description("Lo que suma o resta al saldo del club.")]
    int ClubCents,
    int PlatformCents,
    [property: Description("Saldo del club tras este movimiento.")]
    int BalanceAfterCents,
    string Currency,
    ClubPayoutStatus? PayoutStatus);

public sealed record ClubPayoutsDto(
    [property: Description("Lo acumulado que el club puede cobrar ya.")]
    int BalanceCents,
    [property: Description("Cobros pedidos que van de camino al banco.")]
    int InTransitCents,
    [property: Description("Lo que ya ha llegado al banco del club.")]
    int PaidOutCents,
    [property: Description("Lo ganado con pases desde el principio: la parte del club de cada venta.")]
    int EarnedCents,
    [property: Description("Mínimo para pedir un cobro (Passes:MinPayoutCents).")]
    int MinPayoutCents,
    [property: Description("Días que puede pasar el saldo sin cobrarse antes de que la app lo mande sola (Passes:AutoPayoutDays).")]
    int AutoPayoutDays,
    string Currency,
    int ClubSharePercent,
    [property: Description("Con saldo sin cobrar, el día en que la app lo manda sola a la cuenta del club (Passes:AutoPayoutDays).")]
    DateTimeOffset? AutoPayoutOn,
    [property: Description("null: el club aún no ha dado de alta su cuenta de cobro.")]
    PayoutAccountDto? Account,
    [property: Description("La pasarela de cobros es la simulada: no mueve dinero de verdad.")]
    bool Simulated,
    IReadOnlyList<ClubPayoutDto> Payouts,
    [property: Description("Los movimientos del saldo, del más reciente al más antiguo (hasta 200).")]
    IReadOnlyList<PassMovementDto> Movements);

public sealed record PayoutOnboardingDto(
    [property: Description("Adónde ir: el alta en la pasarela (dirección de fuera) o, si no hace falta, la página de cobros de la app.")]
    string Url);

public sealed record GetClubPayoutsQuery : IQuery<ClubPayoutsDto>;

public sealed record StartPayoutOnboardingCommand : ICommand<PayoutOnboardingDto>;

public sealed record RequestClubPayoutCommand : ICommand<ClubPayoutsDto>;

public sealed record SettlePayoutsCommand : ICommand<PayoutsSettled>;

public sealed record PayoutsSettled(int Sent, int Paid, int Failed, int Automatic, int AccountsUpdated);

// El libro de movimientos: orden, saldo tras cada línea, desde cuándo hay saldo sin cobrar y los conceptos.
internal static class PassLedger
{
    public const string ReturnPath = "/club/pases?tab=cobros";
    public const string AutomaticRequester = "Cobro automático";

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    // A la misma hora van primero las ventas, luego los cobros y luego los devueltos: un cobro rechazado al momento sale y
    // vuelve con la misma hora, y así el saldo tras cada línea nunca cuenta la vuelta antes que la salida.
    public static List<PassTransaction> Ordered(IEnumerable<PassTransaction> rows) =>
        rows.OrderBy(t => t.OccurredAt).ThenBy(t => t.Kind).ThenBy(t => t.Id).ToList();

    // Desde cuándo hay dinero sin cobrar: la última vez que el saldo pasó de cero a positivo y ya no volvió a cero. Un cobro
    // que volvió al saldo no llegó a pagar nada, así que ni su salida ni su vuelta mueven esa fecha.
    public static DateTimeOffset? UnpaidSince(IReadOnlyList<PassTransaction> ordered)
    {
        var returned = ordered.Where(t => t.Kind == PassTransactionKind.PayoutReturned).Select(t => t.PayoutId).OfType<Guid>().ToHashSet();
        var running = 0;
        DateTimeOffset? since = null;
        foreach (var row in ordered)
        {
            if (row.PayoutId is { } payoutId && returned.Contains(payoutId)) continue;
            running += row.ClubCents;
            if (running <= 0) since = null;
            else since ??= row.OccurredAt;
        }
        return running > 0 ? since : null;
    }

    public static string Contents(bool sheet, bool video) =>
        sheet && video ? "acta interna y vídeo" : sheet ? "acta interna" : "vídeo";

    public static string SaleDescription(MatchPass pass, Match? match, IReadOnlyDictionary<Guid, Team> teams)
    {
        var contents = Contents(pass.IncludesSheet, pass.IncludesVideo);
        if (match is null) return $"Pase · {contents}";

        var home = teams.GetValueOrDefault(match.HomeTeamId)?.Name ?? "Local";
        var away = teams.GetValueOrDefault(match.AwayTeamId)?.Name ?? "Visitante";
        var day = SpainTime.Local(match.KickoffAt).ToString("dd-MM-yyyy", Spanish);
        return $"{home} - {away} ({day}) · {contents}";
    }

    public static string Bank(string? last4) => last4 is null ? "la cuenta del club" : $"la cuenta •••• {last4}";

    public static string PayoutDescription(ClubPayout payout) =>
        $"{(payout.Automatic ? "Cobro automático" : "Cobro")} a {Bank(payout.BankLast4)}";

    public static string Money(int cents, string currency) =>
        string.Format(Spanish, "{0:N2} {1}", cents / 100m, currency == "EUR" ? "€" : currency);

    public static DateTimeOffset StartOfDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, SpainTime.Zone.GetUtcOffset(local));
    }
}

// Pide el cobro a la pasarela y deja apuntado lo que conteste. Un fallo de conexión deja el cobro «pedido» (el trabajo de
// cobros lo reintenta con el mismo identificador, sin riesgo de pagar dos veces); un rechazo lo da por fallido y devuelve
// el importe al saldo con su movimiento.
internal static class PayoutDispatch
{
    public static async Task<bool?> SendAsync(
        ClubPayout payout, ClubPayoutAccount account, string clubName, IClubPayoutProvider provider, IPassTransactionStore transactions,
        DateTimeOffset now, ILogger logger, CancellationToken cancellationToken)
    {
        PayoutSendResult result;
        try
        {
            result = await provider.SendAsync(
                new PayoutOrder(payout.Id, account.ProviderAccountId, payout.AmountCents, payout.Currency, $"Atilen · pases de {clubName}"),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "No se ha podido pedir el cobro {Payout} de {Club}: se reintentará", payout.Id, clubName);
            return null;
        }

        if (result.Accepted && result.Reference is { } reference)
        {
            payout.MarkSent(reference, result.ExpectedArrivalAt, now);
            return true;
        }

        Fail(payout, result.Error ?? "rechazado por la pasarela", clubName, transactions, now);
        return false;
    }

    public static void Fail(ClubPayout payout, string reason, string clubName, IPassTransactionStore transactions, DateTimeOffset now)
    {
        if (payout.MarkFailed(reason, now))
            transactions.Add(PassTransaction.ForReturnedPayout(payout, clubName, $"Cobro devuelto al saldo: {reason}", now));
    }
}

internal static class ClubPayoutsView
{
    public static async Task<ClubPayoutsDto> BuildAsync(
        Club club, IClubPayoutAccountStore accounts, IClubPayoutStore payouts, IPassTransactionStore transactions,
        IClubPayoutProvider provider, PassOptions settings, CancellationToken cancellationToken)
    {
        var account = await accounts.GetByClubAsync(club.Id, cancellationToken);
        var ordered = PassLedger.Ordered(await transactions.GetByClubAsync(club.Id, cancellationToken));
        var list = await payouts.GetByClubAsync(club.Id, cancellationToken);
        var statusOf = list.ToDictionary(p => p.Id, p => p.Status);

        var running = 0;
        var movements = new List<PassMovementDto>(ordered.Count);
        foreach (var row in ordered)
        {
            running += row.ClubCents;
            movements.Add(new PassMovementDto(
                row.Id, row.OccurredAt, row.Kind, row.Description, row.ActorName, row.GrossCents, row.ClubCents, row.PlatformCents,
                running, row.Currency, row.PayoutId is { } payoutId && statusOf.TryGetValue(payoutId, out var status) ? status : null));
        }
        movements.Reverse();

        var balance = running;
        var unpaidSince = PassLedger.UnpaidSince(ordered);

        return new ClubPayoutsDto(
            balance,
            list.Where(p => p.IsOpen).Sum(p => p.AmountCents),
            list.Where(p => p.Status == ClubPayoutStatus.Paid).Sum(p => p.AmountCents),
            ordered.Where(t => t.Kind == PassTransactionKind.Sale).Sum(t => t.ClubCents),
            settings.MinPayoutCents,
            settings.AutoPayoutDays,
            settings.Currency,
            settings.ClubSharePercent,
            unpaidSince?.AddDays(settings.AutoPayoutDays),
            account is null ? null : new PayoutAccountDto(account.Status, account.BankLast4, account.ActivatedAt),
            provider.Simulated,
            list.OrderByDescending(p => p.RequestedAt).Take(50).Select(ToDto).ToList(),
            movements.Take(200).ToList());
    }

    private static ClubPayoutDto ToDto(ClubPayout p) =>
        new(p.Id, p.AmountCents, p.Currency, p.Status, p.Automatic, p.BankLast4, p.RequestedByName, p.RequestedAt, p.ExpectedArrivalAt,
            p.PaidAt, p.FailedAt, p.FailureReason);
}

internal sealed class GetClubPayoutsHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    IClubPayoutAccountStore accounts,
    IClubPayoutStore payouts,
    IPassTransactionStore transactions,
    IClubPayoutProvider provider,
    IOptions<PassOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : IQueryHandler<GetClubPayoutsQuery, ClubPayoutsDto>
{
    public async Task<ClubPayoutsDto> Handle(GetClubPayoutsQuery query, CancellationToken cancellationToken)
    {
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);

        // Al volver del alta en la pasarela la cuenta puede seguir «en revisión»: se le pregunta cómo va.
        if (await accounts.GetByClubAsync(club.Id, cancellationToken) is { CanReceivePayouts: false } account)
        {
            var state = await provider.GetAccountAsync(account.ProviderAccountId, cancellationToken);
            if (account.Update(state.Status, state.BankLast4, clock.GetUtcNow()))
                await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await ClubPayoutsView.BuildAsync(club, accounts, payouts, transactions, provider, options.Value, cancellationToken);
    }
}

// Con la pasarela simulada y Passes:SimulatedPayments apagado (Production hasta conectar Stripe Connect) no se abre ninguna
// cuenta de cobro: sin ella el club no puede poner precio a sus pases, así que nunca hay ventas ni saldos de mentira.
internal sealed class StartPayoutOnboardingHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    IClubPayoutAccountStore accounts,
    IClubPayoutProvider provider,
    IOptions<PassOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<StartPayoutOnboardingCommand, PayoutOnboardingDto>
{
    public async Task<PayoutOnboardingDto> Handle(StartPayoutOnboardingCommand command, CancellationToken cancellationToken)
    {
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
        if (provider.Simulated && !options.Value.SimulatedPayments)
            throw new ConflictException(ErrorCode.PayoutsUnavailable);

        var account = await accounts.GetByClubAsync(club.Id, cancellationToken);
        var link = await provider.StartOnboardingAsync(club.Id, account?.ProviderAccountId, PassLedger.ReturnPath, cancellationToken);

        var now = clock.GetUtcNow();
        if (account is null)
        {
            account = ClubPayoutAccount.Open(club.Id, provider.Name, link.AccountId, now);
            accounts.Add(account);
        }

        var state = await provider.GetAccountAsync(account.ProviderAccountId, cancellationToken);
        account.Update(state.Status, state.BankLast4, now);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new PayoutOnboardingDto(link.Url);
    }
}

// «Cobrar»: todo el saldo acumulado, de una vez, a la cuenta de cobro del club.
internal sealed class RequestClubPayoutHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    IClubPayoutAccountStore accounts,
    IClubPayoutStore payouts,
    IPassTransactionStore transactions,
    IClubPayoutProvider provider,
    IOptions<PassOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<RequestClubPayoutHandler> logger) : ICommandHandler<RequestClubPayoutCommand, ClubPayoutsDto>
{
    public async Task<ClubPayoutsDto> Handle(RequestClubPayoutCommand command, CancellationToken cancellationToken)
    {
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
        var account = await accounts.GetByClubAsync(club.Id, cancellationToken)
            ?? throw new ConflictException(ErrorCode.PayoutAccountRequired);
        if (!account.CanReceivePayouts)
            throw new ConflictException(account.Status == PayoutAccountStatus.Restricted ? ErrorCode.PayoutAccountRestricted : ErrorCode.PayoutAccountPending);

        var settings = options.Value;
        var balance = (await transactions.GetByClubAsync(club.Id, cancellationToken)).Sum(t => t.ClubCents);
        if (balance < Math.Max(1, settings.MinPayoutCents))
            throw new ConflictException(ErrorCode.PayoutBelowMinimum,
                PassLedger.Money(settings.MinPayoutCents, settings.Currency), PassLedger.Money(Math.Max(0, balance), settings.Currency));

        var now = clock.GetUtcNow();
        var payout = ClubPayout.Request(account, balance, settings.Currency, currentUser.UserId, club.Name, automatic: false, now);
        payouts.Add(payout);
        transactions.Add(PassTransaction.ForPayout(payout, club.Name, PassLedger.PayoutDescription(payout)));
        // La versión de la cuenta hace de cerrojo: si otro cobro del club se ha guardado mientras tanto, este no sale (409).
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var sent = await PayoutDispatch.SendAsync(payout, account, club.Name, provider, transactions, now, logger, CancellationToken.None);
        await unitOfWork.SaveChangesAsync(CancellationToken.None);

        if (sent == false)
            throw new ConflictException(ErrorCode.PayoutRejected, payout.FailureReason ?? "rechazado");

        return await ClubPayoutsView.BuildAsync(club, accounts, payouts, transactions, provider, settings, cancellationToken);
    }
}

// Trabajo de cobros: reintenta los que se quedaron sin pedir, pregunta por los que van de camino, manda solo el saldo que
// lleva demasiado tiempo sin cobrarse y pone al día las cuentas que la pasarela aún revisaba.
internal sealed class SettlePayoutsHandler(
    IClubStore clubs,
    IClubPayoutAccountStore accounts,
    IClubPayoutStore payouts,
    IPassTransactionStore transactions,
    IClubPayoutProvider provider,
    IOptions<PassOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<SettlePayoutsHandler> logger) : ICommandHandler<SettlePayoutsCommand, PayoutsSettled>
{
    // Un cobro recién pedido lo está mandando su propia petición: el trabajo solo recoge los que llevan un rato parados.
    private static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(2);

    public async Task<PayoutsSettled> Handle(SettlePayoutsCommand command, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow();
        var accountList = await accounts.GetAllAsync(cancellationToken);
        var byClub = accountList.ToDictionary(a => a.ClubId);
        var names = (await clubs.GetByIdsAsync(byClub.Keys, cancellationToken)).ToDictionary(c => c.Id, c => c.Name);
        string NameOf(Guid clubId) => names.GetValueOrDefault(clubId) ?? "Club";

        var updated = 0;
        foreach (var account in accountList.Where(a => !a.CanReceivePayouts))
        {
            var state = await provider.GetAccountAsync(account.ProviderAccountId, cancellationToken);
            if (account.Update(state.Status, state.BankLast4, now)) updated++;
        }

        int sent = 0, paid = 0, failed = 0;
        var open = await payouts.GetOpenAsync(cancellationToken);
        foreach (var payout in open)
        {
            if (!byClub.TryGetValue(payout.ClubId, out var account)) continue;

            if (payout.Status == ClubPayoutStatus.Requested)
            {
                if (now - payout.RequestedAt < StuckAfter) continue;
                var result = await PayoutDispatch.SendAsync(payout, account, NameOf(payout.ClubId), provider, transactions, now, logger, cancellationToken);
                if (result == true) sent++;
                else if (result == false) failed++;
                continue;
            }

            var progress = await provider.GetPayoutAsync(account.ProviderAccountId, payout.ProviderReference!, payout.ExpectedArrivalAt, cancellationToken);
            if (progress.Progress == PayoutProgress.Paid)
            {
                payout.MarkPaid(now);
                paid++;
            }
            else if (progress.Progress == PayoutProgress.Failed)
            {
                PayoutDispatch.Fail(payout, progress.FailureReason ?? "devuelto por el banco", NameOf(payout.ClubId), transactions, now);
                failed++;
            }
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var automatic = 0;
        var busy = open.Where(p => p.IsOpen).Select(p => p.ClubId).ToHashSet();
        var balances = await transactions.GetBalancesAsync(cancellationToken);
        foreach (var account in accountList.Where(a => a.CanReceivePayouts && !busy.Contains(a.ClubId)))
        {
            if (balances.GetValueOrDefault(account.ClubId) <= 0) continue;

            var ledger = PassLedger.Ordered(await transactions.GetByClubAsync(account.ClubId, cancellationToken));
            if (PassLedger.UnpaidSince(ledger) is not { } since || since.AddDays(settings.AutoPayoutDays) > now) continue;

            var balance = ledger.Sum(t => t.ClubCents);
            var clubName = NameOf(account.ClubId);
            var payout = ClubPayout.Request(account, balance, settings.Currency, null, PassLedger.AutomaticRequester, automatic: true, now);
            payouts.Add(payout);
            transactions.Add(PassTransaction.ForPayout(payout, clubName, PassLedger.PayoutDescription(payout)));
            try
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (ConflictException)
            {
                // El club ha pedido su cobro justo ahora: ya está cobrando, no hace falta mandarlo solo.
                logger.LogInformation("Cobro automático de {Club} descartado: el club acaba de pedir el suyo", clubName);
                break;
            }

            await PayoutDispatch.SendAsync(payout, account, clubName, provider, transactions, now, logger, cancellationToken);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            automatic++;
        }

        return new PayoutsSettled(sent, paid, failed, automatic, updated);
    }
}
