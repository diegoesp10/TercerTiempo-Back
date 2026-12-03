using System.ComponentModel;
using FluentValidation;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Teams;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Licensing;

public sealed record LicensedTeamDto(
    Guid TeamId,
    string TeamName,
    string? TeamCrestUrl,
    Guid? SquadId,
    [property: Description("Técnicos de la temporada en este equipo (nombramientos vigentes o pendientes de canjear).")]
    int StaffCount);

public sealed record ClubLicenseDto(
    Guid ClubId,
    string ClubName,
    LicenseStatus Status,
    DateOnly TrialEndsOn,
    DateOnly? PaidUntil,
    [property: Description("Último día con acceso (fin de la prueba o de lo pagado).")]
    DateOnly ValidUntil,
    [property: Description("Días que quedan de acceso; 0 si ha caducado.")]
    int DaysLeft,
    [property: Description("true una vez contratada la licencia de club; antes, la prueba.")]
    bool Contracted,
    BillingInterval? Interval,
    [property: Description("true si la suscripción se renueva sola al acabar el periodo.")]
    bool AutoRenew,
    [property: Description("Cambio de facturación pedido para la próxima renovación.")]
    BillingInterval? NextInterval,
    [property: Description("Licencias de técnico contratadas: la bolsa del club para todos sus equipos.")]
    int StaffSeats,
    [property: Description("Técnicos que quedarán en la próxima renovación si se ha pedido reducirlos.")]
    int? NextStaffSeats,
    [property: Description("Técnicos que admite ahora la licencia: los de la prueba mientras no se ha contratado; después, los contratados.")]
    int StaffLimit,
    [property: Description("Técnicos con nombramiento vigente o pendiente de canjear en todos los equipos del club.")]
    int StaffInUse,
    [property: Description("Día del próximo cobro, si se renueva.")]
    DateOnly? RenewsOn,
    [property: Description("Importe del próximo cobro, si se renueva.")]
    int? RenewalPriceCents,
    [property: Description("Equipos que cubre la licencia (el primer equipo y sus filiales) con el cuerpo técnico de cada uno. Para un técnico o un jugador, solo los suyos.")]
    IReadOnlyList<LicensedTeamDto> Teams,
    [property: Description("Espacio de vídeo del club (lo incluido, las ampliaciones y lo que ocupan sus vídeos), para todos sus equipos.")]
    ClubStorageDto Storage);

public sealed record LicensePriceDto(int MonthlyPriceCents, int YearlyPriceCents);

// Licencia individual de un jugador o un entrenador: sus herramientas propias cuando no le cubre la de un club.
public sealed record IndividualLicenseDto(
    Guid LicenseId,
    [property: Description("Player (jugador) o Coach (entrenador).")]
    LicenseHolder Holder,
    string HolderName,
    LicenseStatus Status,
    DateOnly TrialEndsOn,
    DateOnly? PaidUntil,
    [property: Description("Último día con acceso (fin de la prueba o de lo pagado).")]
    DateOnly ValidUntil,
    [property: Description("Días que quedan de acceso; 0 si ha caducado.")]
    int DaysLeft,
    [property: Description("true una vez contratada; antes, la prueba.")]
    bool Contracted,
    BillingInterval? Interval,
    [property: Description("true si la suscripción se renueva sola al acabar el periodo.")]
    bool AutoRenew,
    [property: Description("Cambio de facturación pedido para la próxima renovación.")]
    BillingInterval? NextInterval,
    [property: Description("Día del próximo cobro, si se renueva.")]
    DateOnly? RenewsOn,
    [property: Description("Importe del próximo cobro, si se renueva.")]
    int? RenewalPriceCents,
    [property: Description("Precio de la licencia individual de esta cuenta, al mes y al año.")]
    LicensePriceDto Price,
    [property: Description("true si ahora le cubre la licencia de su club: no necesita la individual mientras siga en un equipo con licencia.")]
    bool CoveredByClub);

public sealed record LicensingCatalogDto(
    [property: Description("Licencia de club: el primer equipo y sus filiales, con todas las funciones para el club.")]
    LicensePriceDto Club,
    [property: Description("Cada licencia de técnico: una cuenta del cuerpo técnico en cualquiera de los equipos del club.")]
    LicensePriceDto StaffSeat,
    string Currency,
    [property: Description("Días de prueba, los mismos para un club y para la licencia individual.")]
    int TrialDays,
    [property: Description("Técnicos que admite la prueba.")]
    int TrialStaffSeats,
    [property: Description("Licencias de técnico que puede tener un club como mucho.")]
    int MaxStaffSeats,
    [property: Description("Días que se mantiene el acceso tras el fin de lo pagado mientras se cobra la renovación.")]
    int RenewalGraceDays,
    [property: Description("Pasarela de pago en uso; «mock» = pago simulado, sin cobro real.")]
    string Provider,
    [property: Description("Licencia individual de un jugador sin club: su seguimiento de equipos y jugadores.")]
    LicensePriceDto IndividualPlayer,
    [property: Description("Licencia individual de un entrenador sin club: su biblioteca, su planificación, su seguimiento y la previa de los partidos.")]
    LicensePriceDto IndividualCoach,
    [property: Description("Cada ampliación del espacio de vídeo del club (StoragePackGb más).")]
    LicensePriceDto StoragePack,
    [property: Description("GB de vídeo que incluye la licencia de club, también durante la prueba (GB decimales, como los factura Cloudflare R2).")]
    int IncludedStorageGb,
    [property: Description("GB de cada ampliación del espacio.")]
    int StoragePackGb,
    [property: Description("Ampliaciones de espacio que puede tener un club como mucho.")]
    int MaxStoragePacks);

public sealed record LicensingStatusDto(
    [property: Description("true si la cuenta pertenece a algún equipo con licencia vigente (prueba o pagada).")]
    bool Licensed,
    [property: Description("Licencias de los clubes de la cuenta (club: la suya; técnico o jugador: las de los clubes de sus equipos).")]
    IReadOnlyList<ClubLicenseDto> Licenses,
    LicensingCatalogDto Catalog,
    [property: Description("true si la cuenta puede usar sus herramientas propias (biblioteca, planificación, seguimiento y, el entrenador, la previa): por la licencia de su club o por la individual.")]
    bool AccountLicensed,
    [property: Description("Licencia individual del jugador o del entrenador: la que tiene o, si no le cubre la de ningún club, la prueba que estrena. null para clubes y para quien nunca la ha necesitado.")]
    IndividualLicenseDto? Individual);

public sealed record LicenseCheckoutDto(
    string SessionId,
    [property: Description("Página a la que llevar a quien paga. Con la pasarela simulada es una ruta del propio frontal.")]
    string Url,
    [property: Description("Club, Player o Coach: de quién es la licencia que se paga.")]
    LicenseHolder Holder,
    [property: Description("El club, o el jugador o el entrenador de la licencia individual.")]
    string HolderName,
    [property: Description("Equipos que cubre la licencia de club: el primer equipo y sus filiales (vacío en la individual).")]
    IReadOnlyList<string> TeamNames,
    BillingInterval Interval,
    [property: Description("Licencias de técnico que se contratan con la de club (0 en la individual).")]
    int StaffSeats,
    [property: Description("Lo que se cobra hoy (0 si aún queda prueba o periodo pagado).")]
    int AmountCents,
    [property: Description("Precio de cada periodo (mes o año): la licencia de club más los técnicos, o la individual.")]
    int PeriodPriceCents,
    [property: Description("Día del primer cobro.")]
    DateOnly FirstChargeOn,
    string Currency,
    string Provider,
    PaymentStatus Status,
    [property: Description("Avisos de la pasarela de esta licencia desde que se abrió el pago (la cola de eventos), del más reciente al primero.")]
    IReadOnlyList<PaymentEventDto>? Events = null,
    [property: Description("Ampliaciones de espacio que pasan a la suscripción nueva: las ya pagadas si se vuelve a contratar con el periodo en marcha.")]
    int StoragePacks = 0);

public sealed record GetLicensingCatalogQuery : IQuery<LicensingCatalogDto>;

public sealed record GetLicensingStatusQuery : IQuery<LicensingStatusDto>;

public sealed record GetClubLicenseQuery : IQuery<ClubLicenseDto>;

public sealed record BeginLicenseCheckoutCommand(
    [property: Description("Monthly (cada mes) o Yearly (un pago al año).")]
    BillingInterval Interval,
    [property: Description("Licencias de técnico que se contratan ya con la de club (0 = solo el club; se pueden añadir después).")]
    int StaffSeats) : ICommand<LicenseCheckoutDto>;

public sealed record GetLicenseCheckoutQuery(string SessionId) : IQuery<LicenseCheckoutDto>;

public sealed record ConfirmLicensePaymentCommand(string SessionId) : ICommand<ClubLicenseDto>;

public sealed record ChangeLicenseRenewalCommand(BillingInterval Interval) : ICommand<ClubLicenseDto>;

public sealed record ChangeStaffSeatsCommand(
    [property: Description("Licencias de técnico que quiere tener el club.")]
    int StaffSeats) : ICommand<ClubLicenseDto>;

public sealed record ChangeStoragePacksCommand(
    [property: Description("Ampliaciones del espacio de vídeo que quiere tener el club (0 = solo lo que incluye la licencia).")]
    int StoragePacks) : ICommand<ClubLicenseDto>;

public sealed record CancelLicenseRenewalCommand : ICommand<ClubLicenseDto>;

public sealed record ResumeLicenseRenewalCommand : ICommand<ClubLicenseDto>;

public sealed record GetMyLicenseQuery : IQuery<IndividualLicenseDto>;

public sealed record BeginMyLicenseCheckoutCommand(
    [property: Description("Monthly (cada mes) o Yearly (un pago al año).")]
    BillingInterval Interval) : ICommand<LicenseCheckoutDto>;

public sealed record ConfirmMyLicensePaymentCommand(string SessionId) : ICommand<IndividualLicenseDto>;

public sealed record ChangeMyLicenseRenewalCommand(BillingInterval Interval) : ICommand<IndividualLicenseDto>;

public sealed record CancelMyLicenseRenewalCommand : ICommand<IndividualLicenseDto>;

public sealed record ResumeMyLicenseRenewalCommand : ICommand<IndividualLicenseDto>;

public sealed record HandleLicenseWebhookCommand(string Payload, string? Signature) : ICommand<bool>;

public sealed record RenewDueLicensesCommand : ICommand<int>;

internal sealed class BeginLicenseCheckoutValidator : AbstractValidator<BeginLicenseCheckoutCommand>
{
    public BeginLicenseCheckoutValidator()
    {
        RuleFor(x => x.Interval).IsInEnum().WithCatalogMessage(ErrorCode.LicensePlanInvalid);
        RuleFor(x => x.StaffSeats).GreaterThanOrEqualTo(0).WithName("Técnicos");
    }
}

internal sealed class BeginMyLicenseCheckoutValidator : AbstractValidator<BeginMyLicenseCheckoutCommand>
{
    public BeginMyLicenseCheckoutValidator() => RuleFor(x => x.Interval).IsInEnum().WithCatalogMessage(ErrorCode.LicensePlanInvalid);
}

internal sealed class ChangeLicenseRenewalValidator : AbstractValidator<ChangeLicenseRenewalCommand>
{
    public ChangeLicenseRenewalValidator() => RuleFor(x => x.Interval).IsInEnum().WithCatalogMessage(ErrorCode.LicensePlanInvalid);
}

internal sealed class ChangeMyLicenseRenewalValidator : AbstractValidator<ChangeMyLicenseRenewalCommand>
{
    public ChangeMyLicenseRenewalValidator() => RuleFor(x => x.Interval).IsInEnum().WithCatalogMessage(ErrorCode.LicensePlanInvalid);
}

internal sealed class ChangeStaffSeatsValidator : AbstractValidator<ChangeStaffSeatsCommand>
{
    public ChangeStaffSeatsValidator() => RuleFor(x => x.StaffSeats).GreaterThanOrEqualTo(0).WithName("Técnicos");
}

internal sealed class ChangeStoragePacksValidator : AbstractValidator<ChangeStoragePacksCommand>
{
    public ChangeStoragePacksValidator() => RuleFor(x => x.StoragePacks).GreaterThanOrEqualTo(0).WithName("Ampliaciones de espacio");
}

internal static class LicenseTexts
{
    public static string Staff(int count) => count == 1 ? "1 técnico" : $"{count} técnicos";

    public static string StoragePacks(int count) => count == 1 ? "1 ampliación de espacio" : $"{count} ampliaciones de espacio";

    public static string Subscription(AccountLicense license, int staffSeats, int storagePacks = 0) => license.Holder switch
    {
        LicenseHolder.Player => "individual de jugador",
        LicenseHolder.Coach => "individual de entrenador",
        _ => "club" + (staffSeats > 0 ? $" + {Staff(staffSeats)}" : "") + (storagePacks > 0 ? $" + {StoragePacks(storagePacks)}" : ""),
    };
}

// Cuenta el cuerpo técnico de los equipos del club y monta la vista de la licencia (renovación, técnicos contratados y
// en uso, equipos que cubre), o la de la licencia individual de un jugador o un entrenador.
internal sealed class LicenseDescriber(
    IClubStore clubs,
    IPlayerStore players,
    ICoachStore coaches,
    ITeamStore teams,
    ISquadStore squads,
    ICompetitionStore competitions,
    ICoachAppointmentStore appointments,
    ILicensingCatalog catalog,
    ClubVideoSpace videoSpace,
    IOptions<LicensingOptions> options,
    TimeProvider clock)
{
    public async Task<LicensingCatalogDto> CatalogAsync(CancellationToken cancellationToken)
    {
        var o = await catalog.GetAsync(cancellationToken);
        return new(Price(o, LicenseItem.Club), Price(o, LicenseItem.StaffSeat), o.Currency, o.TrialDays, o.TrialStaffSeats, o.MaxStaffSeats,
            AccountLicense.RenewalGraceDays, options.Value.Provider, Price(o, LicenseItem.IndividualPlayer), Price(o, LicenseItem.IndividualCoach),
            Price(o, LicenseItem.StoragePack), o.IncludedStorageGb, o.StoragePackGb, o.MaxStoragePacks);
    }

    private static LicensePriceDto Price(LicensingSettings settings, LicenseItem item) =>
        new(settings.For(item).MonthlyPriceCents, settings.For(item).YearlyPriceCents);

    // Nombre del dueño: el club, o el jugador o el entrenador de la licencia individual.
    public async Task<string> HolderNameAsync(AccountLicense license, CancellationToken cancellationToken) => license.Holder switch
    {
        LicenseHolder.Player => (await players.GetByIdAsync(license.HolderId, cancellationToken))?.DisplayName ?? "Jugador",
        LicenseHolder.Coach => (await coaches.GetByIdAsync(license.HolderId, cancellationToken))?.DisplayName ?? "Entrenador",
        _ => (await clubs.GetByIdAsync(license.HolderId, cancellationToken))?.Name ?? "Club",
    };

    // Nombramientos de la temporada en curso que ocupan plaza: vigentes o pendientes de canjear.
    public async Task<int> StaffCountAsync(Guid teamId, CancellationToken cancellationToken) =>
        (await StaffCountsAsync([teamId], cancellationToken)).GetValueOrDefault(teamId);

    // Las licencias de técnico son una bolsa del club: cuentan los técnicos de todos sus equipos.
    public async Task<int> ClubStaffCountAsync(Club club, CancellationToken cancellationToken) =>
        (await StaffCountsAsync(club.Teams.Select(t => t.TeamId), cancellationToken)).Values.Sum();

    // La temporada en curso de cada equipo y sus nombramientos, para todos los equipos a la vez.
    private async Task<(IReadOnlyDictionary<Guid, Season> Seasons, Dictionary<Guid, int> Staff)> SeasonsAndStaffAsync(
        IEnumerable<Guid> teamIds, CancellationToken cancellationToken)
    {
        var seasons = (await competitions.GetByTeamsAsync(teamIds, cancellationToken: cancellationToken))
            .Where(pair => pair.Value.CurrentSeason is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value.CurrentSeason!);
        var today = SquadAccess.Today(clock);
        var staff = seasons.Count == 0
            ? new Dictionary<Guid, int>()
            : (await appointments.GetByTeamsAndSeasonsAsync(seasons.Keys, seasons.Values.Select(s => s.Id), cancellationToken))
                .Where(a => seasons.TryGetValue(a.TeamId, out var season) && season.Id == a.SeasonId)
                .Where(a => a.StatusOn(today) is AppointmentStatus.Pending or AppointmentStatus.Active)
                .GroupBy(a => a.TeamId)
                .ToDictionary(g => g.Key, g => g.Count());
        return (seasons, staff);
    }

    private async Task<Dictionary<Guid, int>> StaffCountsAsync(IEnumerable<Guid> teamIds, CancellationToken cancellationToken) =>
        (await SeasonsAndStaffAsync(teamIds, cancellationToken)).Staff;

    // Los técnicos de la licencia deben cubrir los nombramientos que ya tiene el club.
    public async Task EnsureStaffFitsAsync(Club club, int staffSeats, CancellationToken cancellationToken)
    {
        var inUse = await ClubStaffCountAsync(club, cancellationToken);
        if (inUse > staffSeats)
            throw new ConflictException(ErrorCode.LicenseStaffSeatsTooFew, LicenseTexts.Staff(inUse), LicenseTexts.Staff(staffSeats));
    }

    // onlyTeams: para un técnico o un jugador, sus equipos (no se le enseña el cuerpo técnico del resto del club).
    public async Task<ClubLicenseDto> DescribeAsync(AccountLicense license, CancellationToken cancellationToken, IReadOnlySet<Guid>? onlyTeams = null)
    {
        var today = SquadAccess.Today(clock);
        var o = await catalog.GetAsync(cancellationToken);
        var club = await clubs.GetByIdAsync(license.HolderId, cancellationToken);

        // Equipos, temporadas, plantillas y nombramientos de todos los equipos cubiertos en unas pocas consultas.
        var wanted = (club?.Teams.OrderBy(t => t.AddedAt) ?? Enumerable.Empty<ClubTeam>())
            .Where(t => onlyTeams is null || onlyTeams.Contains(t.TeamId))
            .Select(t => t.TeamId)
            .ToList();
        var teamMap = (await teams.GetByIdsAsync(wanted, cancellationToken)).ToDictionary(t => t.Id);
        var found = wanted.Where(teamMap.ContainsKey).ToList();
        var (seasons, staff) = await SeasonsAndStaffAsync(found, cancellationToken);
        var squadByTeam = seasons.Count == 0
            ? new Dictionary<Guid, Guid>()
            : (await squads.GetRefsAsync(seasons.Keys, seasons.Values.Select(s => s.Id), cancellationToken))
                .Where(s => seasons.TryGetValue(s.TeamId, out var season) && season.Id == s.SeasonId)
                .GroupBy(s => s.TeamId)
                .ToDictionary(g => g.Key, g => g.First().Id);

        var covered = found
            .Select(id => teamMap[id])
            .Select(team => new LicensedTeamDto(
                team.Id, team.Name, team.CrestLink(),
                squadByTeam.TryGetValue(team.Id, out var squadId) ? squadId : null,
                staff.GetValueOrDefault(team.Id)))
            .ToList();

        var used = club is null ? 0 : await videoSpace.UsedBytesAsync(club, cancellationToken);
        return new ClubLicenseDto(
            license.HolderId, club?.Name ?? "Club", license.StatusOn(today),
            license.TrialEndsOn, license.PaidUntil, license.ValidUntil,
            Math.Max(0, license.ValidUntil.DayNumber - today.DayNumber + 1),
            license.IsContracted, license.Interval, license.AutoRenew, license.NextInterval,
            license.StaffSeats, license.NextStaffSeats, license.StaffLimit(o.TrialStaffSeats), covered.Sum(t => t.StaffCount),
            license.RenewsOn, RenewalPrice(license, o), covered, ClubVideoSpace.Summary(license, o, used));
    }

    public async Task<IndividualLicenseDto> DescribeIndividualAsync(AccountLicense license, bool coveredByClub, CancellationToken cancellationToken)
    {
        var today = SquadAccess.Today(clock);
        var o = await catalog.GetAsync(cancellationToken);
        return new IndividualLicenseDto(
            license.Id, license.Holder, await HolderNameAsync(license, cancellationToken), license.StatusOn(today),
            license.TrialEndsOn, license.PaidUntil, license.ValidUntil,
            Math.Max(0, license.ValidUntil.DayNumber - today.DayNumber + 1),
            license.IsContracted, license.Interval, license.AutoRenew, license.NextInterval,
            license.RenewsOn, RenewalPrice(license, o), Price(o, license.Item), coveredByClub);
    }

    private static int? RenewalPrice(AccountLicense license, LicensingSettings settings) =>
        license.IsRenewing
            ? settings.SubscriptionPriceCents(license.Item, license.NextInterval ?? license.Interval!.Value, license.RenewalStaffSeats, license.RenewalStoragePacks)
            : null;

    public async Task<LicenseCheckoutDto> DescribeAsync(LicensePayment payment, AccountLicense license, string url, CancellationToken cancellationToken)
    {
        var teamNames = new List<string>();
        if (license.Holder == LicenseHolder.Club && await clubs.GetByIdAsync(license.HolderId, cancellationToken) is { } club)
        {
            var ordered = club.Teams.OrderBy(t => t.AddedAt).Select(t => t.TeamId).ToList();
            var teamMap = (await teams.GetByIdsAsync(ordered, cancellationToken)).ToDictionary(t => t.Id);
            teamNames = ordered.Where(teamMap.ContainsKey).Select(id => teamMap[id].Name).ToList();
        }

        // Sin cobro hoy, el primero llega al acabar lo que ya cubría la licencia (una vez dada de alta, su renovación).
        var firstCharge = DateOnly.FromDateTime(payment.CreatedAt.UtcDateTime);
        if (payment.AmountCents == 0)
            firstCharge = license.RenewsOn ?? license.ValidUntil.AddDays(1);
        return new LicenseCheckoutDto(
            payment.SessionId, url, license.Holder, await HolderNameAsync(license, cancellationToken), teamNames, payment.Interval,
            payment.StaffSeats, payment.AmountCents, payment.PeriodPriceCents, firstCharge, payment.Currency, payment.Provider, payment.Status,
            StoragePacks: payment.StoragePacks);
    }
}

// La licencia de la cuenta que hace la petición: la del club (solo clubes) o la individual (solo jugadores y
// entrenadores), y la comprobación de que un pago es de una de ellas.
internal sealed class LicenseAccounts(ICurrentUser currentUser, ILicenseGate gate, IClubStore clubs, ILicenseStore licenses)
{
    public async Task<(Club Club, AccountLicense License)> CurrentClubAsync(CancellationToken cancellationToken)
    {
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
        return (club, await gate.EnsureForClubAsync(club, cancellationToken));
    }

    public async Task<AccountLicense> CurrentIndividualAsync(CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated) throw new UnauthenticatedException();
        if (currentUser.CoachId is { } coachId) return await gate.EnsureIndividualAsync(LicenseHolder.Coach, coachId, cancellationToken);
        if (currentUser.PlayerId is { } playerId) return await gate.EnsureIndividualAsync(LicenseHolder.Player, playerId, cancellationToken);
        throw new ForbiddenException(ErrorCode.LicenseIndividualOnly);
    }

    // Si ahora le cubre la licencia de un club (la de su equipo), la individual no le hace falta.
    public Task<bool> CoveredByClubAsync(CancellationToken cancellationToken) => gate.IsViewerLicensedAsync(currentUser, cancellationToken);

    // El pago y su licencia, solo si la licencia es de quien lo pide (si no, como si no existiera).
    public async Task<(LicensePayment Payment, AccountLicense License)> OwnPaymentAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated) throw new UnauthenticatedException();
        var payment = await licenses.GetPaymentBySessionAsync(sessionId, cancellationToken);
        var license = payment is null ? null : await licenses.GetByIdAsync(payment.LicenseId, cancellationToken);
        if (payment is null || license is null || !IsOwn(license))
            throw new NotFoundException(ErrorCode.LicensePaymentNotFound, sessionId);
        return (payment, license);
    }

    private bool IsOwn(AccountLicense license) => license.Holder switch
    {
        LicenseHolder.Club => currentUser.ClubId is { } club && license.ClubId == club,
        LicenseHolder.Player => currentUser.PlayerId is { } player && license.PlayerId == player,
        LicenseHolder.Coach => currentUser.CoachId is { } coach && license.CoachId == coach,
        _ => false,
    };
}

// Lo que hacen igual la licencia de club y la individual: abrir el pago de la suscripción y cambiar, cancelar o
// reactivar su renovación (con su aviso en la campanita si toca).
internal sealed class LicenseSubscriptions(
    ILicenseStore licenses,
    ILicensePaymentGateway gateway,
    LicenseDescriber describer,
    ILicensingCatalog catalog,
    Alerts.LicenseAlertSync alertSync,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
    public async Task<LicenseCheckoutDto> BeginCheckoutAsync(AccountLicense license, BillingInterval interval, int staffSeats, CancellationToken cancellationToken)
    {
        var today = SquadAccess.Today(clock);
        if (license.IsRenewing && license.IsActiveOn(today))
            throw new ConflictException(ErrorCode.LicenseSubscriptionActive);
        var o = await catalog.GetAsync(cancellationToken);

        // Lo que queda de prueba o de un periodo ya pagado no se pierde: el primer cobro llega al acabarse. Las
        // ampliaciones de espacio ya pagadas pasan a la suscripción nueva.
        var deferUntil = license.IsActiveOn(today) ? license.ValidUntil : (DateOnly?)null;
        var storagePacks = license.StoragePacksToCarry(today);
        var request = new CheckoutRequest(
            license.Id, license.Holder, license.HolderId, await describer.HolderNameAsync(license, cancellationToken), license.Item,
            interval, staffSeats, o.PriceCents(license.Item, interval), o.PriceCents(LicenseItem.StaffSeat, interval),
            o.Currency, deferUntil, license.CustomerRef, storagePacks, o.PriceCents(LicenseItem.StoragePack, interval));

        var session = await gateway.BeginCheckoutAsync(request, cancellationToken);
        var payment = LicensePayment.Begin(
            license, LicensePaymentKind.Subscription, interval, staffSeats, deferUntil is null ? request.PeriodPriceCents : 0,
            request.PeriodPriceCents, o.Currency, gateway.Provider, session.SessionId, clock.GetUtcNow(), storagePacks);
        licenses.AddPayment(payment);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await describer.DescribeAsync(payment, license, session.Url, cancellationToken);
    }

    public async Task ChangeRenewalAsync(AccountLicense license, BillingInterval interval, CancellationToken cancellationToken)
    {
        license.ChangeRenewal(interval, SquadAccess.Today(clock), clock.GetUtcNow());
        if (license.SubscriptionRef is { } subscription)
            await gateway.ChangeRenewalAsync(subscription, license.Item, interval, license.RenewalStaffSeats, license.RenewalStoragePacks, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task CancelRenewalAsync(AccountLicense license, CancellationToken cancellationToken)
    {
        license.CancelRenewal(clock.GetUtcNow());
        if (license.SubscriptionRef is { } subscription)
            await gateway.CancelRenewalAsync(subscription, cancellationToken);
        // Si ya está dentro del plazo de aviso, lo ve enseguida en su campanita.
        await alertSync.SyncAsync(license, null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task ResumeRenewalAsync(AccountLicense license, CancellationToken cancellationToken)
    {
        license.ResumeRenewal(SquadAccess.Today(clock), clock.GetUtcNow());
        if (license.SubscriptionRef is { } subscription)
            await gateway.ResumeRenewalAsync(subscription, cancellationToken);
        // Vuelve a renovarse: los avisos de caducidad ya no aplican.
        await alertSync.SyncAsync(license, null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

// Alta de una suscripción cuando la pasarela confirma el pago: desde la vuelta a la página de pago o desde el webhook,
// lo que llegue antes (la otra vía ya no cambia nada).
internal sealed class LicenseCheckoutCompletion(
    ILicenseStore licenses,
    ILicensePaymentGateway gateway,
    Alerts.LicenseAlertSync alertSync,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
    public async Task<AccountLicense> CompleteAsync(LicensePayment payment, CancellationToken cancellationToken)
    {
        var license = await licenses.GetByIdAsync(payment.LicenseId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.LicenseNotFound, payment.LicenseId);
        if (payment.IsPaid) return license;

        var result = await gateway.GetCheckoutAsync(payment.SessionId, cancellationToken);
        if (!result.Completed)
            throw new ConflictException(ErrorCode.LicensePaymentNotConfirmed);

        var now = clock.GetUtcNow();
        var today = SquadAccess.Today(clock);
        license.Subscribe(payment.Interval, payment.StaffSeats, gateway.Provider, result.SubscriptionRef, result.CustomerRef, now, payment.StoragePacks);
        if (payment.AmountCents > 0)
            license.RecordPaidPeriod(result.PeriodEnd ?? license.NextPeriodEnd(payment.Interval, today), now);
        payment.MarkPaid(now);
        await alertSync.SyncAsync(license, null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return license;
    }
}

internal sealed class GetLicensingCatalogHandler(LicenseDescriber describer) : IQueryHandler<GetLicensingCatalogQuery, LicensingCatalogDto>
{
    public Task<LicensingCatalogDto> Handle(GetLicensingCatalogQuery query, CancellationToken cancellationToken) =>
        describer.CatalogAsync(cancellationToken);
}

internal sealed class GetLicensingStatusHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    ILicenseStore licenses,
    IClubStore clubs,
    ISquadStore squads,
    IPlayerStore players,
    LicenseDescriber describer,
    TimeProvider clock) : IQueryHandler<GetLicensingStatusQuery, LicensingStatusDto>
{
    public async Task<LicensingStatusDto> Handle(GetLicensingStatusQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } userId) throw new UnauthenticatedException();
        var today = SquadAccess.Today(clock);
        var list = new List<ClubLicenseDto>();

        if (currentUser.ClubId is { } clubId && await clubs.GetByIdAsync(clubId, cancellationToken) is { } club)
        {
            list.Add(await describer.DescribeAsync(await gate.EnsureForClubAsync(club, cancellationToken), cancellationToken));
        }
        else
        {
            var ownTeams = new List<Guid>();
            if (currentUser.CoachId is { } coachId)
                ownTeams.AddRange((await squads.GetRefsByCoachAsync(coachId, today, cancellationToken)).Select(s => s.TeamId));
            else if (await players.GetByUserIdAsync(userId, cancellationToken) is { } player
                && await squads.GetByPlayerAsync(player.Id, cancellationToken) is { } own)
                ownTeams.Add(own.TeamId);

            // Una licencia por club, con solo los equipos de la cuenta.
            var byClub = new Dictionary<Guid, (Club Club, HashSet<Guid> Teams)>();
            foreach (var teamId in ownTeams.Distinct())
            {
                if (await clubs.GetByTeamAsync(teamId, cancellationToken) is not { } owner) continue;
                if (!byClub.TryGetValue(owner.Id, out var entry)) byClub[owner.Id] = entry = (owner, []);
                entry.Teams.Add(teamId);
            }
            foreach (var (owner, teams) in byClub.Values)
                list.Add(await describer.DescribeAsync(await gate.EnsureForClubAsync(owner, cancellationToken), cancellationToken, teams));
        }

        var licensed = await gate.IsViewerLicensedAsync(currentUser, cancellationToken);
        var accountLicensed = await gate.HasAccountLicenseAsync(currentUser, cancellationToken);
        return new LicensingStatusDto(licensed, list, await describer.CatalogAsync(cancellationToken), accountLicensed,
            await IndividualAsync(licensed, cancellationToken));
    }

    // La individual se enseña si ya existe o si hace falta (no le cubre ningún club: HasAccountLicenseAsync ya ha
    // estrenado su prueba); a quien le cubre su club y nunca la ha tenido no se le crea.
    private async Task<IndividualLicenseDto?> IndividualAsync(bool coveredByClub, CancellationToken cancellationToken)
    {
        var license = currentUser.CoachId is { } coachId ? await licenses.GetByCoachAsync(coachId, cancellationToken)
            : currentUser.PlayerId is { } playerId ? await licenses.GetByPlayerAsync(playerId, cancellationToken)
            : null;
        return license is null ? null : await describer.DescribeIndividualAsync(license, coveredByClub, cancellationToken);
    }
}

internal sealed class GetClubLicenseHandler(LicenseAccounts accounts, LicenseDescriber describer) : IQueryHandler<GetClubLicenseQuery, ClubLicenseDto>
{
    public async Task<ClubLicenseDto> Handle(GetClubLicenseQuery query, CancellationToken cancellationToken)
    {
        var (_, license) = await accounts.CurrentClubAsync(cancellationToken);
        return await describer.DescribeAsync(license, cancellationToken);
    }
}

internal sealed class BeginLicenseCheckoutHandler(
    LicenseAccounts accounts,
    LicenseSubscriptions subscriptions,
    LicenseDescriber describer,
    ILicensingCatalog catalog) : ICommandHandler<BeginLicenseCheckoutCommand, LicenseCheckoutDto>
{
    public async Task<LicenseCheckoutDto> Handle(BeginLicenseCheckoutCommand command, CancellationToken cancellationToken)
    {
        var (club, license) = await accounts.CurrentClubAsync(cancellationToken);
        (await catalog.GetAsync(cancellationToken)).EnsureStaffSeatsAllowed(command.StaffSeats);
        await describer.EnsureStaffFitsAsync(club, command.StaffSeats, cancellationToken);
        return await subscriptions.BeginCheckoutAsync(license, command.Interval, command.StaffSeats, cancellationToken);
    }
}

internal sealed class GetLicenseCheckoutHandler(
    LicenseAccounts accounts,
    ILicensePaymentGateway gateway,
    IPaymentEventInbox inbox,
    LicenseDescriber describer) : IQueryHandler<GetLicenseCheckoutQuery, LicenseCheckoutDto>
{
    public async Task<LicenseCheckoutDto> Handle(GetLicenseCheckoutQuery query, CancellationToken cancellationToken)
    {
        var (payment, license) = await accounts.OwnPaymentAsync(query.SessionId, cancellationToken);
        var dto = await describer.DescribeAsync(payment, license, gateway.Provider == "mock" ? $"/pago/{payment.SessionId}" : string.Empty, cancellationToken);
        // La página de pago enseña cómo avanzan los avisos de la pasarela (el alta, el primer cobro).
        var events = await inbox.ListAsync(20, payment.LicenseId, payment.CreatedAt.AddMinutes(-1), cancellationToken);
        return dto with { Events = events };
    }
}

internal sealed class ConfirmLicensePaymentHandler(
    LicenseAccounts accounts,
    LicenseCheckoutCompletion completion,
    LicenseDescriber describer) : ICommandHandler<ConfirmLicensePaymentCommand, ClubLicenseDto>
{
    public async Task<ClubLicenseDto> Handle(ConfirmLicensePaymentCommand command, CancellationToken cancellationToken)
    {
        var (payment, license) = await accounts.OwnPaymentAsync(command.SessionId, cancellationToken);
        if (license.Holder != LicenseHolder.Club) throw new NotFoundException(ErrorCode.LicensePaymentNotFound, command.SessionId);
        return await describer.DescribeAsync(await completion.CompleteAsync(payment, cancellationToken), cancellationToken);
    }
}

internal sealed class ChangeLicenseRenewalHandler(LicenseAccounts accounts, LicenseSubscriptions subscriptions, LicenseDescriber describer)
    : ICommandHandler<ChangeLicenseRenewalCommand, ClubLicenseDto>
{
    public async Task<ClubLicenseDto> Handle(ChangeLicenseRenewalCommand command, CancellationToken cancellationToken)
    {
        var (_, license) = await accounts.CurrentClubAsync(cancellationToken);
        await subscriptions.ChangeRenewalAsync(license, command.Interval, cancellationToken);
        return await describer.DescribeAsync(license, cancellationToken);
    }
}

// Licencias de técnico del club, una vez contratada la de club. Las que se añaden valen ya y, con un periodo pagado,
// se cobra al momento su parte proporcional hasta la renovación (llega como factura de la pasarela a la cola de
// eventos); las que se quitan, desde la próxima renovación, y nunca por debajo de los nombramientos que ya hay.
internal sealed class ChangeStaffSeatsHandler(
    LicenseAccounts accounts,
    ILicensePaymentGateway gateway,
    LicenseDescriber describer,
    ILicensingCatalog catalog,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ChangeStaffSeatsCommand, ClubLicenseDto>
{
    public async Task<ClubLicenseDto> Handle(ChangeStaffSeatsCommand command, CancellationToken cancellationToken)
    {
        var (club, license) = await accounts.CurrentClubAsync(cancellationToken);
        var o = await catalog.GetAsync(cancellationToken);
        o.EnsureStaffSeatsAllowed(command.StaffSeats);
        if (command.StaffSeats < license.StaffSeats)
            await describer.EnsureStaffFitsAsync(club, command.StaffSeats, cancellationToken);

        var today = SquadAccess.Today(clock);
        var added = license.ChangeStaffSeats(command.StaffSeats, today, clock.GetUtcNow());
        var interval = license.Interval!.Value;
        var chargeNow = license.StaffSeatsProrationCents(added, o.PriceCents(LicenseItem.StaffSeat, interval), today);
        if (license.SubscriptionRef is { } subscription)
            await gateway.ChangeStaffSeatsAsync(
                new StaffSeatsChange(license.Id, subscription, license.RenewalStaffSeats, chargeNow, license.ValidUntil), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await describer.DescribeAsync(license, cancellationToken);
    }
}

// Ampliaciones del espacio de vídeo del club, como los técnicos: una vez contratada la de club, las que se añaden valen ya
// y, con un periodo pagado, se cobra al momento su parte proporcional hasta la renovación; las que se quitan, desde la
// próxima renovación, y nunca por debajo de lo que ya ocupan los vídeos del club.
internal sealed class ChangeStoragePacksHandler(
    LicenseAccounts accounts,
    ILicensePaymentGateway gateway,
    LicenseDescriber describer,
    ClubVideoSpace videoSpace,
    VideoStorageAlerts storageAlerts,
    ILicensingCatalog catalog,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ChangeStoragePacksCommand, ClubLicenseDto>
{
    public async Task<ClubLicenseDto> Handle(ChangeStoragePacksCommand command, CancellationToken cancellationToken)
    {
        var (club, license) = await accounts.CurrentClubAsync(cancellationToken);
        var o = await catalog.GetAsync(cancellationToken);
        o.EnsureStoragePacksAllowed(command.StoragePacks);
        if (command.StoragePacks < license.StoragePacksInEffect)
            await videoSpace.EnsureFitsAsync(club, o, command.StoragePacks, cancellationToken);

        var today = SquadAccess.Today(clock);
        var added = license.ChangeStoragePacks(command.StoragePacks, today, clock.GetUtcNow());
        var interval = license.Interval!.Value;
        var chargeNow = license.StoragePacksProrationCents(added, o.PriceCents(LicenseItem.StoragePack, interval), today);
        if (license.SubscriptionRef is { } subscription)
            await gateway.ChangeStoragePacksAsync(
                new StoragePacksChange(license.Id, subscription, license.RenewalStoragePacks, chargeNow, license.ValidUntil), cancellationToken);
        // Con otro espacio, los avisos de poco espacio se recalculan: al ampliar se resuelven y al reducir pueden volver.
        await storageAlerts.SyncAsync(club, license, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await describer.DescribeAsync(license, cancellationToken);
    }
}

internal sealed class CancelLicenseRenewalHandler(LicenseAccounts accounts, LicenseSubscriptions subscriptions, LicenseDescriber describer)
    : ICommandHandler<CancelLicenseRenewalCommand, ClubLicenseDto>
{
    public async Task<ClubLicenseDto> Handle(CancelLicenseRenewalCommand command, CancellationToken cancellationToken)
    {
        var (_, license) = await accounts.CurrentClubAsync(cancellationToken);
        await subscriptions.CancelRenewalAsync(license, cancellationToken);
        return await describer.DescribeAsync(license, cancellationToken);
    }
}

internal sealed class ResumeLicenseRenewalHandler(LicenseAccounts accounts, LicenseSubscriptions subscriptions, LicenseDescriber describer)
    : ICommandHandler<ResumeLicenseRenewalCommand, ClubLicenseDto>
{
    public async Task<ClubLicenseDto> Handle(ResumeLicenseRenewalCommand command, CancellationToken cancellationToken)
    {
        var (club, license) = await accounts.CurrentClubAsync(cancellationToken);
        await describer.EnsureStaffFitsAsync(club, license.StaffSeats, cancellationToken);
        await subscriptions.ResumeRenewalAsync(license, cancellationToken);
        return await describer.DescribeAsync(license, cancellationToken);
    }
}

// Licencia individual del jugador o del entrenador que pregunta (la crea con su prueba si aún no la tenía).
internal sealed class GetMyLicenseHandler(LicenseAccounts accounts, LicenseDescriber describer) : IQueryHandler<GetMyLicenseQuery, IndividualLicenseDto>
{
    public async Task<IndividualLicenseDto> Handle(GetMyLicenseQuery query, CancellationToken cancellationToken)
    {
        var license = await accounts.CurrentIndividualAsync(cancellationToken);
        return await describer.DescribeIndividualAsync(license, await accounts.CoveredByClubAsync(cancellationToken), cancellationToken);
    }
}

// Contratar la individual: no hace falta (ni se cobra) mientras le cubre la licencia de su club.
internal sealed class BeginMyLicenseCheckoutHandler(LicenseAccounts accounts, LicenseSubscriptions subscriptions)
    : ICommandHandler<BeginMyLicenseCheckoutCommand, LicenseCheckoutDto>
{
    public async Task<LicenseCheckoutDto> Handle(BeginMyLicenseCheckoutCommand command, CancellationToken cancellationToken)
    {
        var license = await accounts.CurrentIndividualAsync(cancellationToken);
        if (await accounts.CoveredByClubAsync(cancellationToken)) throw new ConflictException(ErrorCode.LicenseCoveredByClub);
        return await subscriptions.BeginCheckoutAsync(license, command.Interval, 0, cancellationToken);
    }
}

internal sealed class ConfirmMyLicensePaymentHandler(
    LicenseAccounts accounts,
    LicenseCheckoutCompletion completion,
    LicenseDescriber describer) : ICommandHandler<ConfirmMyLicensePaymentCommand, IndividualLicenseDto>
{
    public async Task<IndividualLicenseDto> Handle(ConfirmMyLicensePaymentCommand command, CancellationToken cancellationToken)
    {
        var (payment, license) = await accounts.OwnPaymentAsync(command.SessionId, cancellationToken);
        if (!license.IsIndividual) throw new NotFoundException(ErrorCode.LicensePaymentNotFound, command.SessionId);
        var completed = await completion.CompleteAsync(payment, cancellationToken);
        return await describer.DescribeIndividualAsync(completed, await accounts.CoveredByClubAsync(cancellationToken), cancellationToken);
    }
}

internal sealed class ChangeMyLicenseRenewalHandler(LicenseAccounts accounts, LicenseSubscriptions subscriptions, LicenseDescriber describer)
    : ICommandHandler<ChangeMyLicenseRenewalCommand, IndividualLicenseDto>
{
    public async Task<IndividualLicenseDto> Handle(ChangeMyLicenseRenewalCommand command, CancellationToken cancellationToken)
    {
        var license = await accounts.CurrentIndividualAsync(cancellationToken);
        await subscriptions.ChangeRenewalAsync(license, command.Interval, cancellationToken);
        return await describer.DescribeIndividualAsync(license, await accounts.CoveredByClubAsync(cancellationToken), cancellationToken);
    }
}

internal sealed class CancelMyLicenseRenewalHandler(LicenseAccounts accounts, LicenseSubscriptions subscriptions, LicenseDescriber describer)
    : ICommandHandler<CancelMyLicenseRenewalCommand, IndividualLicenseDto>
{
    public async Task<IndividualLicenseDto> Handle(CancelMyLicenseRenewalCommand command, CancellationToken cancellationToken)
    {
        var license = await accounts.CurrentIndividualAsync(cancellationToken);
        await subscriptions.CancelRenewalAsync(license, cancellationToken);
        return await describer.DescribeIndividualAsync(license, await accounts.CoveredByClubAsync(cancellationToken), cancellationToken);
    }
}

internal sealed class ResumeMyLicenseRenewalHandler(LicenseAccounts accounts, LicenseSubscriptions subscriptions, LicenseDescriber describer)
    : ICommandHandler<ResumeMyLicenseRenewalCommand, IndividualLicenseDto>
{
    public async Task<IndividualLicenseDto> Handle(ResumeMyLicenseRenewalCommand command, CancellationToken cancellationToken)
    {
        var license = await accounts.CurrentIndividualAsync(cancellationToken);
        await subscriptions.ResumeRenewalAsync(license, cancellationToken);
        return await describer.DescribeIndividualAsync(license, await accounts.CoveredByClubAsync(cancellationToken), cancellationToken);
    }
}

// Aviso de la pasarela (webhook de Stripe): se comprueba la firma y se guarda en la cola de eventos; lo aplica después
// el proceso de la cola, con reintentos. Así Stripe recibe su respuesta enseguida y un fallo al aplicarlo no lo pierde.
internal sealed class HandleLicenseWebhookHandler(
    ILicensePaymentGateway gateway,
    IPaymentEventInbox inbox,
    IPaymentEventSignal signal) : ICommandHandler<HandleLicenseWebhookCommand, bool>
{
    public async Task<bool> Handle(HandleLicenseWebhookCommand command, CancellationToken cancellationToken)
    {
        var received = gateway.ReadWebhook(command.Payload, command.Signature);
        var added = await inbox.AddAsync(new PaymentEventInput(gateway.Provider, received.ExternalId, received.Type, command.Payload, null), cancellationToken);
        if (added) signal.Signal();
        return added;
    }
}

// Renovaciones con la pasarela simulada: al llegar el día de renovación de una suscripción, la pasarela simulada genera
// en la cola el mismo aviso que mandaría Stripe (factura cobrada) y la cola lo aplica. Con Stripe no hace nada: cobra
// Stripe y avisa su webhook.
internal sealed class RenewDueLicensesHandler(
    ILicenseStore licenses,
    ILicensePaymentGateway gateway,
    IPaymentSimulator simulator,
    TimeProvider clock) : ICommandHandler<RenewDueLicensesCommand, int>
{
    public async Task<int> Handle(RenewDueLicensesCommand command, CancellationToken cancellationToken)
    {
        if (gateway.RenewsByWebhook || !simulator.Enabled) return 0;

        var today = SquadAccess.Today(clock);
        var renewed = 0;
        foreach (var license in await licenses.GetRenewingAsync(gateway.Provider, cancellationToken))
        {
            if (license.RenewsOn is not { } due || due > today) continue;
            await simulator.EmitAsync(license, SimulatedLicenseEvent.RenewalPaid, cancellationToken);
            renewed++;
        }
        return renewed;
    }
}
