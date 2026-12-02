using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Admin;

// Estado de cobro de una licencia para el administrador:
//   trial        en prueba sin contratar;
//   trial-plan   en prueba con la licencia ya contratada (el primer cobro llega al acabarla);
//   active       pagada y al día;
//   grace        se pasó la fecha de renovación y el cobro está pendiente (días de cortesía);
//   unpaid       caducada con la renovación activa: no se ha podido cobrar;
//   cancelled    caducada tras cancelar la renovación (no debe nada);
//   trial-ended  acabó la prueba sin contratar.
public static class LicenseBillingState
{
    public const string Trial = "trial";
    public const string TrialWithPlan = "trial-plan";
    public const string Active = "active";
    public const string Grace = "grace";
    public const string Unpaid = "unpaid";
    public const string Cancelled = "cancelled";
    public const string TrialEnded = "trial-ended";
}

public sealed record LicensesOverviewDto(
    LicensesSummaryDto Summary,
    IReadOnlyList<AdminLicenseDto> Licenses,
    IReadOnlyList<AdminLicensePaymentDto> Payments,
    string Currency,
    DateOnly Today,
    [property: System.ComponentModel.Description("Pasarela en uso: mock (simulada, con simulador) o stripe.")]
    string Provider = "mock");

public sealed record LicensesSummaryDto(
    int Total,
    int Trial,
    int Paying,
    int Grace,
    int Unpaid,
    int Inactive,
    int OwedCents,
    int CollectedCents,
    int MonthlyRecurringCents,
    int PendingCheckouts);

public sealed record AdminLicenseDto(
    Guid Id,
    [property: System.ComponentModel.Description("Club, Player o Coach: la licencia de un club o la individual de un jugador o un entrenador.")]
    LicenseHolder Holder,
    Guid HolderId,
    [property: System.ComponentModel.Description("El club, o el jugador o el entrenador de la individual.")]
    string HolderName,
    [property: System.ComponentModel.Description("Equipos que cubre la licencia de club: el primer equipo y sus filiales (vacío en la individual).")]
    IReadOnlyList<string> TeamNames,
    string State,
    bool HasAccess,
    bool Contracted,
    BillingInterval? Interval,
    bool AutoRenew,
    BillingInterval? NextInterval,
    [property: System.ComponentModel.Description("Licencias de técnico contratadas.")]
    int StaffSeats,
    [property: System.ComponentModel.Description("Técnicos de la próxima renovación si se ha pedido reducirlos.")]
    int? NextStaffSeats,
    DateOnly TrialEndsOn,
    DateOnly? PaidUntil,
    DateOnly? RenewsOn,
    int? NextChargeCents,
    int OwedCents,
    DateOnly? OwedSince,
    int PaidCents,
    DateTimeOffset? LastPaymentAt,
    string? Provider,
    [property: System.ComponentModel.Description("Ampliaciones del espacio de vídeo contratadas.")]
    int StoragePacks = 0,
    [property: System.ComponentModel.Description("Ampliaciones de la próxima renovación si se ha pedido reducirlas.")]
    int? NextStoragePacks = null,
    [property: System.ComponentModel.Description("Espacio de vídeo del club, en bytes (0 en la individual).")]
    long StorageLimitBytes = 0,
    [property: System.ComponentModel.Description("Lo que ocupan sus vídeos y sus subidas en curso, en bytes.")]
    long StorageUsedBytes = 0);

public sealed record AdminLicensePaymentDto(
    Guid Id,
    LicenseHolder Holder,
    string HolderName,
    LicensePaymentKind Kind,
    BillingInterval Interval,
    int StaffSeats,
    int AmountCents,
    int PeriodPriceCents,
    PaymentStatus Status,
    string Provider,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PaidAt,
    string? FailureReason = null,
    int StoragePacks = 0);

public sealed record GetLicensesOverviewQuery(int Payments = 100) : IQuery<LicensesOverviewDto>;

internal sealed class GetLicensesOverviewHandler(
    ILicenseStore licenses,
    IClubStore clubs,
    IPlayerStore players,
    ICoachStore coaches,
    ITeamStore teams,
    ILicensingCatalog catalog,
    ILicensePaymentGateway gateway,
    IMatchVideoStore videos,
    IVideoUploadStore uploads,
    TimeProvider clock) : IQueryHandler<GetLicensesOverviewQuery, LicensesOverviewDto>
{
    public async Task<LicensesOverviewDto> Handle(GetLicensesOverviewQuery query, CancellationToken cancellationToken)
    {
        var settings = await catalog.GetAsync(cancellationToken);
        var today = SquadAccess.Today(clock);
        var all = await licenses.GetAllAsync(cancellationToken);
        var payments = await licenses.GetAllPaymentsAsync(cancellationToken);

        // Nombres de los dueños (clubes, jugadores y entrenadores) y equipos de cada club, en unas pocas consultas.
        var clubMap = (await clubs.GetByIdsAsync(all.Select(l => l.ClubId).OfType<Guid>(), cancellationToken)).ToDictionary(c => c.Id);
        var playerNames = (await players.GetByIdsAsync(all.Select(l => l.PlayerId).OfType<Guid>(), cancellationToken)).ToDictionary(p => p.Id, p => p.DisplayName);
        var coachNames = (await coaches.GetByIdsAsync(all.Select(l => l.CoachId).OfType<Guid>(), cancellationToken)).ToDictionary(c => c.Id, c => c.DisplayName);
        var holderNames = all.ToDictionary(l => l.Id, l => l.Holder switch
        {
            LicenseHolder.Player => playerNames.GetValueOrDefault(l.HolderId, "Jugador eliminado"),
            LicenseHolder.Coach => coachNames.GetValueOrDefault(l.HolderId, "Entrenador eliminado"),
            _ => clubMap.GetValueOrDefault(l.HolderId)?.Name ?? "Club eliminado",
        });
        var clubTeams = clubMap.Values.ToDictionary(c => c.Id, c => c.Teams.OrderBy(t => t.AddedAt).Select(t => t.TeamId).ToList());
        var teamNameById = (await teams.GetByIdsAsync(clubTeams.Values.SelectMany(ids => ids).Distinct(), cancellationToken))
            .ToDictionary(t => t.Id, t => t.Name);
        var teamNames = clubTeams.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)pair.Value.Select(id => teamNameById.GetValueOrDefault(id)).OfType<string>().ToList());

        var paidByLicense = payments.Where(p => p.IsPaid).GroupBy(p => p.LicenseId)
            .ToDictionary(g => g.Key, g => (Total: g.Sum(p => p.AmountCents), Last: g.Max(p => p.PaidAt)));

        // Lo que ocupa cada club: sus vídeos y lo que reservan sus subidas en curso, de todos sus equipos.
        var bytesByTeam = new Dictionary<Guid, long>(await videos.SizeByTeamAsync(null, cancellationToken));
        foreach (var open in await uploads.GetOpenByTeamsAsync(null, clock.GetUtcNow(), cancellationToken))
            bytesByTeam[open.TeamId] = bytesByTeam.GetValueOrDefault(open.TeamId) + open.Session.SizeBytes;
        var usedByClub = clubTeams.ToDictionary(pair => pair.Key, pair => pair.Value.Distinct().Sum(id => bytesByTeam.GetValueOrDefault(id)));

        var rows = all
            .Select(license => ToDto(license, settings, today, holderNames.GetValueOrDefault(license.Id, "—"),
                license.ClubId is { } clubId ? teamNames.GetValueOrDefault(clubId, []) : [], paidByLicense.GetValueOrDefault(license.Id),
                license.ClubId is { } owner ? usedByClub.GetValueOrDefault(owner) : 0))
            .OrderBy(r => StateOrder(r.State))
            .ThenBy(r => r.HolderName)
            .ToList();

        var monthly = all
            .Where(l => l.IsRenewing && l.StatusOn(today) == LicenseStatus.Active && l.PaidUntil >= today)
            .Sum(l => l.Interval == BillingInterval.Yearly
                ? settings.SubscriptionPriceCents(l.Item, BillingInterval.Yearly, l.StaffSeats, l.StoragePacks) / 12
                : settings.SubscriptionPriceCents(l.Item, BillingInterval.Monthly, l.StaffSeats, l.StoragePacks));

        var summary = new LicensesSummaryDto(
            rows.Count,
            rows.Count(r => r.State is LicenseBillingState.Trial or LicenseBillingState.TrialWithPlan),
            rows.Count(r => r.State == LicenseBillingState.Active),
            rows.Count(r => r.State == LicenseBillingState.Grace),
            rows.Count(r => r.State == LicenseBillingState.Unpaid),
            rows.Count(r => r.State is LicenseBillingState.Cancelled or LicenseBillingState.TrialEnded),
            rows.Sum(r => r.OwedCents),
            payments.Where(p => p.IsPaid).Sum(p => p.AmountCents),
            monthly,
            payments.Count(p => p.Status == PaymentStatus.Pending && p.Kind == LicensePaymentKind.Subscription));

        var holderOf = all.ToDictionary(l => l.Id, l => l.Holder);
        var recent = payments
            .OrderByDescending(p => p.PaidAt ?? p.CreatedAt)
            .Take(Math.Clamp(query.Payments, 1, 500))
            .Select(p => new AdminLicensePaymentDto(
                p.Id,
                holderOf.GetValueOrDefault(p.LicenseId, LicenseHolder.Club),
                holderNames.GetValueOrDefault(p.LicenseId, "Cuenta eliminada"),
                p.Kind, p.Interval, p.StaffSeats, p.AmountCents, p.PeriodPriceCents, p.Status, p.Provider, p.CreatedAt, p.PaidAt, p.FailureReason,
                p.StoragePacks))
            .ToList();

        return new LicensesOverviewDto(summary, rows, recent, settings.Currency, today, gateway.Provider);
    }

    internal static AdminLicenseDto ToDto(
        AccountLicense license,
        LicensingSettings settings,
        DateOnly today,
        string holderName,
        IReadOnlyList<string> teamNames,
        (int Total, DateTimeOffset? Last) paid,
        long storageUsedBytes = 0)
    {
        var status = license.StatusOn(today);
        var state = StateOf(license, status, today);

        // Lo que se cobra en la próxima renovación (con los cambios pedidos, si los hay).
        int? nextCharge = license.Interval is { } interval
            ? settings.SubscriptionPriceCents(license.Item, license.NextInterval ?? interval, license.RenewalStaffSeats, license.RenewalStoragePacks)
            : null;
        var owes = state is LicenseBillingState.Grace or LicenseBillingState.Unpaid;

        return new AdminLicenseDto(
            license.Id,
            license.Holder,
            license.HolderId,
            holderName,
            teamNames,
            state,
            status != LicenseStatus.Expired,
            license.IsContracted,
            license.Interval,
            license.AutoRenew,
            license.NextInterval,
            license.StaffSeats,
            license.NextStaffSeats,
            license.TrialEndsOn,
            license.PaidUntil,
            license.RenewsOn,
            nextCharge,
            owes ? nextCharge ?? 0 : 0,
            owes ? license.ValidUntil.AddDays(1) : null,
            paid.Total,
            paid.Last,
            license.Provider,
            license.StoragePacks,
            license.NextStoragePacks,
            license.StorageLimitBytes(settings.IncludedStorageGb, settings.StoragePackGb),
            storageUsedBytes);
    }

    private static string StateOf(AccountLicense license, LicenseStatus status, DateOnly today) => status switch
    {
        LicenseStatus.Trial => license.IsContracted ? LicenseBillingState.TrialWithPlan : LicenseBillingState.Trial,
        LicenseStatus.Active when license.RenewsOn is { } renews && renews <= today => LicenseBillingState.Grace,
        LicenseStatus.Active => LicenseBillingState.Active,
        _ when !license.IsContracted => LicenseBillingState.TrialEnded,
        _ when license.AutoRenew => LicenseBillingState.Unpaid,
        _ => LicenseBillingState.Cancelled,
    };

    private static int StateOrder(string state) => state switch
    {
        LicenseBillingState.Unpaid => 0,
        LicenseBillingState.Grace => 1,
        LicenseBillingState.TrialWithPlan => 2,
        LicenseBillingState.Trial => 3,
        LicenseBillingState.Active => 4,
        LicenseBillingState.TrialEnded => 5,
        _ => 6,
    };
}
