using System.ComponentModel;
using System.Globalization;
using FluentValidation;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Matches;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Passes;

public sealed record HistoryClubDto(Guid Id, string Name);

public sealed record PassHistoryRowDto(
    Guid Id,
    string Code,
    DateTimeOffset CreatedAt,
    Guid ClubId,
    string ClubName,
    string TeamName,
    MatchDto? Match,
    [property: Description("Quién lo generó: el club o un técnico, con su nombre.")]
    string CreatedBy,
    [property: Description("Salió de una solicitud de acceso aprobada.")]
    bool FromRequest,
    string? Recipient,
    bool IncludesSheet,
    bool IncludesVideo,
    bool AllowsDownload,
    int PriceCents,
    string Currency,
    MatchPassStatus Status,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RedeemedAt,
    string? RedeemedBy,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? PaidAt,
    int? PaidCents,
    int? ClubShareCents,
    int? PlatformShareCents,
    [property: Description("Pasarela que cobró la venta (fake = la simulada).")]
    string? Provider,
    string? PaymentReference);

public sealed record PassHistoryDto(
    int Total,
    int Pending,
    int Redeemed,
    int Revoked,
    int Expired,
    int Sold,
    int GrossCents,
    int ClubShareCents,
    int PlatformShareCents,
    string Currency,
    [property: Description("Los más recientes, hasta 1.000; los demás se ven acotando por club o por fechas.")]
    IReadOnlyList<PassHistoryRowDto> Passes,
    IReadOnlyList<HistoryClubDto> Clubs);

public sealed record PassTransactionRowDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    PassTransactionKind Kind,
    Guid ClubId,
    string ClubName,
    string Description,
    string? PassCode,
    string? Actor,
    int GrossCents,
    int ClubCents,
    int PlatformCents,
    [property: Description("Saldo del club tras este movimiento.")]
    int ClubBalanceAfterCents,
    string Currency,
    string Provider,
    string? Reference,
    [property: Description("En los cobros, cómo va: Requested, InTransit, Paid o Failed.")]
    ClubPayoutStatus? PayoutStatus,
    string? PayoutReference,
    DateTimeOffset? PayoutPaidAt,
    string? PayoutFailureReason);

public sealed record PassTransactionsDto(
    int Total,
    int SalesCount,
    int GrossCents,
    int ClubCreditCents,
    int PlatformCents,
    [property: Description("Lo que han cobrado los clubes en el intervalo: sus cobros menos los devueltos.")]
    int PaidOutCents,
    [property: Description("Saldo que los clubes tienen sin cobrar ahora mismo, sin mirar las fechas del filtro.")]
    int PendingBalanceCents,
    [property: Description("Cobros de camino al banco ahora mismo.")]
    int InTransitCents,
    string Currency,
    [property: Description("Los más recientes, hasta 1.000; los demás se ven acotando por club o por fechas.")]
    IReadOnlyList<PassTransactionRowDto> Transactions,
    IReadOnlyList<HistoryClubDto> Clubs);

public sealed record GetPassHistoryQuery(Guid? ClubId, DateOnly? From, DateOnly? To) : IQuery<PassHistoryDto>;

public sealed record GetPassTransactionsQuery(Guid? ClubId, DateOnly? From, DateOnly? To) : IQuery<PassTransactionsDto>;

internal sealed class GetPassHistoryValidator : AbstractValidator<GetPassHistoryQuery>
{
    public GetPassHistoryValidator() =>
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).When(x => x.From.HasValue && x.To.HasValue);
}

internal sealed class GetPassTransactionsValidator : AbstractValidator<GetPassTransactionsQuery>
{
    public GetPassTransactionsValidator() =>
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).When(x => x.From.HasValue && x.To.HasValue);
}

internal static class PassHistoryFilters
{
    public const int MaxRows = 1000;

    private static readonly StringComparer SpanishOrder = StringComparer.Create(CultureInfo.GetCultureInfo("es-ES"), ignoreCase: true);

    // Días enteros de la hora de aquí: «hasta» incluye todo ese día.
    public static PassHistoryFilter Of(Guid? clubId, DateOnly? from, DateOnly? to) =>
        new(clubId, from is { } f ? PassLedger.StartOfDay(f) : null, to is { } t ? PassLedger.StartOfDay(t.AddDays(1)) : null);

    public static IReadOnlyList<HistoryClubDto> Clubs(IEnumerable<Club> clubs) =>
        clubs.OrderBy(c => c.Name, SpanishOrder).Select(c => new HistoryClubDto(c.Id, c.Name)).ToList();
}

// Histórico de pases del administrador: todos los generados, cómo se hicieron (quién, para quién, si salió de una
// solicitud), qué pasó con ellos y, si se vendieron, cómo se pagaron.
internal sealed class GetPassHistoryHandler(
    IMatchPassStore passes,
    IPassSaleStore sales,
    IClubStore clubs,
    ICoachStore coaches,
    IMatchStore matches,
    ITeamStore teams,
    IOptions<PassOptions> options,
    TimeProvider clock) : IQueryHandler<GetPassHistoryQuery, PassHistoryDto>
{
    public async Task<PassHistoryDto> Handle(GetPassHistoryQuery query, CancellationToken cancellationToken)
    {
        var filter = PassHistoryFilters.Of(query.ClubId, query.From, query.To);
        var now = clock.GetUtcNow();
        var all = await passes.GetInRangeAsync(filter, cancellationToken);
        var saleOf = (await sales.GetByPassFilterAsync(filter, cancellationToken)).ToDictionary(s => s.PassId);
        var statuses = all.Select(p => p.StatusOn(now)).ToList();

        var shown = all.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).Take(PassHistoryFilters.MaxRows).ToList();
        var clubList = await clubs.GetAllAsync(cancellationToken);
        var clubNames = clubList.ToDictionary(c => c.Id, c => c.Name);
        var coachNames = (await coaches.GetByIdsAsync(shown.Where(p => p.CreatedByCoachId is not null).Select(p => p.CreatedByCoachId!.Value), cancellationToken))
            .ToDictionary(c => c.Id, c => c.DisplayName);
        var matchMap = (await matches.GetByIdsAsync(shown.Select(p => p.MatchId), cancellationToken)).ToDictionary(m => m.Id);
        var teamMap = await PassContext.TeamsOfAsync(matchMap.Values, teams, cancellationToken);

        var rows = shown.Select(p =>
        {
            var sale = saleOf.GetValueOrDefault(p.Id);
            var createdBy = p.CreatedByCoachId is { } coachId
                ? $"{coachNames.GetValueOrDefault(coachId) ?? "Técnico"} (técnico)"
                : $"{clubNames.GetValueOrDefault(p.CreatedByClubId ?? p.ClubId) ?? "Club"} (club)";
            return new PassHistoryRowDto(
                p.Id, p.Code, p.CreatedAt, p.ClubId, clubNames.GetValueOrDefault(p.ClubId) ?? "Club dado de baja",
                teamMap.GetValueOrDefault(p.TeamId)?.Name ?? "Equipo",
                matchMap.GetValueOrDefault(p.MatchId) is { } match ? MatchMapper.ToDto(match, teamMap) : null,
                createdBy, p.RequestId is not null, p.Recipient, p.IncludesSheet, p.IncludesVideo, p.AllowsDownload, p.PriceCents, p.Currency,
                p.StatusOn(now), p.ExpiresAt, p.RedeemedAt, p.RedeemedByName, p.RevokedAt,
                sale?.PaidAt, sale?.AmountCents, sale?.ClubShareCents, sale?.PlatformShareCents, sale?.Provider, sale?.PaymentReference);
        }).ToList();

        var sold = saleOf.Values.ToList();
        return new PassHistoryDto(
            all.Count,
            statuses.Count(s => s == MatchPassStatus.Pending),
            statuses.Count(s => s == MatchPassStatus.Redeemed),
            statuses.Count(s => s == MatchPassStatus.Revoked),
            statuses.Count(s => s == MatchPassStatus.Expired),
            sold.Count,
            sold.Sum(s => s.AmountCents),
            sold.Sum(s => s.ClubShareCents),
            sold.Sum(s => s.PlatformShareCents),
            options.Value.Currency,
            rows,
            PassHistoryFilters.Clubs(clubList));
    }
}

// Histórico interno de transacciones del administrador: el libro de movimientos entero (ventas, cobros y cobros
// devueltos), con el saldo de cada club tras cada línea y cómo va cada cobro.
internal sealed class GetPassTransactionsHandler(
    IPassTransactionStore transactions,
    IClubPayoutStore payouts,
    IClubStore clubs,
    IOptions<PassOptions> options) : IQueryHandler<GetPassTransactionsQuery, PassTransactionsDto>
{
    public async Task<PassTransactionsDto> Handle(GetPassTransactionsQuery query, CancellationToken cancellationToken)
    {
        var filter = PassHistoryFilters.Of(query.ClubId, query.From, query.To);
        var all = await transactions.GetInRangeAsync(filter, cancellationToken);
        var shown = all.OrderByDescending(t => t.OccurredAt).ThenByDescending(t => t.Kind).ThenByDescending(t => t.Id)
            .Take(PassHistoryFilters.MaxRows).ToList();

        // El saldo tras cada línea sale de todo el libro de su club, también de lo anterior al filtro.
        var balanceAfter = new Dictionary<Guid, int>();
        foreach (var club in (await transactions.GetLinesAsync(shown.Select(t => t.ClubId), cancellationToken)).GroupBy(l => l.ClubId))
        {
            var running = 0;
            foreach (var line in club.OrderBy(l => l.OccurredAt).ThenBy(l => l.Kind).ThenBy(l => l.Id))
            {
                running += line.ClubCents;
                balanceAfter[line.Id] = running;
            }
        }

        var payoutMap = (await payouts.GetByIdsAsync(shown.Where(t => t.PayoutId is not null).Select(t => t.PayoutId!.Value), cancellationToken))
            .ToDictionary(p => p.Id);
        var rows = shown.Select(t =>
        {
            var payout = t.PayoutId is { } id ? payoutMap.GetValueOrDefault(id) : null;
            return new PassTransactionRowDto(
                t.Id, t.OccurredAt, t.Kind, t.ClubId, t.ClubName, t.Description, t.PassCode, t.ActorName, t.GrossCents, t.ClubCents, t.PlatformCents,
                balanceAfter.GetValueOrDefault(t.Id), t.Currency, t.Provider, t.Reference,
                payout?.Status, payout?.ProviderReference, payout?.PaidAt, payout?.FailureReason);
        }).ToList();

        var balances = await transactions.GetBalancesAsync(cancellationToken);
        var open = await payouts.GetOpenAsync(cancellationToken);
        bool InFilter(Guid clubId) => query.ClubId is not { } only || only == clubId;
        var sales = all.Where(t => t.Kind == PassTransactionKind.Sale).ToList();

        return new PassTransactionsDto(
            all.Count,
            sales.Count,
            sales.Sum(t => t.GrossCents),
            sales.Sum(t => t.ClubCents),
            all.Sum(t => t.PlatformCents),
            -all.Where(t => t.Kind is PassTransactionKind.Payout or PassTransactionKind.PayoutReturned).Sum(t => t.ClubCents),
            balances.Where(b => InFilter(b.Key) && b.Value > 0).Sum(b => b.Value),
            open.Where(p => InFilter(p.ClubId)).Sum(p => p.AmountCents),
            options.Value.Currency,
            rows,
            PassHistoryFilters.Clubs(await clubs.GetAllAsync(cancellationToken)));
    }
}
