using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Licensing;

namespace TercerTiempo.Application.Alerts;

public sealed record AlertDto(
    Guid Id,
    AlertKind Kind,
    string Title,
    string Message,
    [property: Description("Ruta del frontal a la que lleva el aviso.")]
    string? Link,
    [property: Description("Día al que se refiere: el último con acceso en los de caducidad; el del partido o del entrenamiento en los suyos.")]
    DateOnly? DueOn,
    DateTimeOffset CreatedAt,
    [property: Description("Ya se vio en la campanita: deja de contar y pasa a «Anteriores».")]
    bool Seen,
    bool Read,
    [property: Description("true si ya no aplica (por ejemplo, el club reactivó la renovación o el jugador cambió su respuesta).")]
    bool Resolved);

public sealed record ClubAlertsDto(
    [property: Description("Avisos nuevos (sin ver y vigentes): el número de la campanita.")]
    int Unread,
    [property: Description("Los avisos nuevos y los últimos anteriores (vistos o resueltos), del más reciente al más antiguo.")]
    IReadOnlyList<AlertDto> Alerts,
    [property: Description("Huella de la campanita: el latido de la sesión (POST /api/presence) devuelve la de ahora y, mientras coincida, no hace falta volver a pedir los avisos.")]
    string Stamp = "");

public sealed record GetClubAlertsQuery : IQuery<ClubAlertsDto>;

public sealed record GetAlertsStampQuery : IQuery<string>;

public sealed record MarkAlertReadCommand(Guid AlertId) : ICommand<ClubAlertsDto>;

public sealed record MarkAllAlertsReadCommand : ICommand<ClubAlertsDto>;

public sealed record MarkAlertsSeenCommand(IReadOnlyList<Guid> AlertIds) : ICommand<ClubAlertsDto>;

public sealed record SyncLicenseAlertsCommand : ICommand<LicenseAlertsSynced>;

public sealed record LicenseAlertsSynced(int Raised, int Resolved, int Purged = 0);

internal static class ClubAlerts
{
    // Los nuevos salen todos (hasta este tope); de los anteriores, solo los últimos.
    public const int NewShown = 50;
    public const int EarlierShown = 20;

    public static ClubAlertsDto ToDto(IEnumerable<Alert> alerts)
    {
        var list = alerts.OrderByDescending(a => a.CreatedAt).ToList();
        var shown = list.Where(a => a.IsNew).Take(NewShown).Concat(list.Where(a => !a.IsNew).Take(EarlierShown));
        return new ClubAlertsDto(list.Count(a => a.IsNew), shown.OrderByDescending(a => a.CreatedAt).Select(Dto).ToList());
    }

    public static ClubAlertsDto ToDto(AlertPage page) => new(page.Unseen, page.Latest.Select(Dto).ToList());

    private static AlertDto Dto(Alert a) =>
        new(a.Id, a.Kind, a.Title, a.Message, a.Link, a.DueOn, a.CreatedAt, a.IsSeen, a.IsRead, a.IsResolved);

    // La campanita de la cuenta que mira: el club, el jugador o el técnico que lleva en el token. El administrador no
    // tiene. Se cuentan los nuevos en SQL y solo se leen los que se enseñan.
    public static async Task<ClubAlertsDto> MineAsync(ICurrentUser user, IAlertStore alerts, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) throw new UnauthenticatedException();
        // La huella antes que la página: un aviso que llegue entre las dos sale en la página y cambia la huella siguiente
        // (una carga de más), nunca al revés (un aviso que la campanita no volvería a pedir).
        var stamp = await StampAsync(user, alerts, cancellationToken);
        return ToDto(await alerts.GetPageForAsync(user.ClubId, user.PlayerId, user.CoachId, NewShown, EarlierShown, cancellationToken)) with { Stamp = stamp };
    }

    public static async Task<string> StampAsync(ICurrentUser user, IAlertStore alerts, CancellationToken cancellationToken)
    {
        var s = await alerts.GetStampForAsync(user.ClubId, user.PlayerId, user.CoachId, cancellationToken);
        return $"{s.Total}.{s.Unseen}.{s.Unread}.{s.Unresolved}";
    }
}

internal sealed class GetAlertsStampHandler(ICurrentUser currentUser, IAlertStore alerts) : IQueryHandler<GetAlertsStampQuery, string>
{
    public Task<string> Handle(GetAlertsStampQuery query, CancellationToken cancellationToken) =>
        ClubAlerts.StampAsync(currentUser, alerts, cancellationToken);
}

internal sealed class GetClubAlertsHandler(ICurrentUser currentUser, IAlertStore alerts) : IQueryHandler<GetClubAlertsQuery, ClubAlertsDto>
{
    public Task<ClubAlertsDto> Handle(GetClubAlertsQuery query, CancellationToken cancellationToken) =>
        ClubAlerts.MineAsync(currentUser, alerts, cancellationToken);
}

internal sealed class MarkAlertReadHandler(ICurrentUser currentUser, IAlertStore alerts, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<MarkAlertReadCommand, ClubAlertsDto>
{
    public async Task<ClubAlertsDto> Handle(MarkAlertReadCommand command, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated) throw new UnauthenticatedException();
        var alert = await alerts.GetByIdAsync(command.AlertId, cancellationToken);
        if (alert is null || !alert.IsFor(currentUser.ClubId, currentUser.PlayerId, currentUser.CoachId))
            throw new NotFoundException(ErrorCode.AlertNotFound, command.AlertId);

        alert.MarkRead(clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ClubAlerts.MineAsync(currentUser, alerts, cancellationToken);
    }
}

internal sealed class MarkAlertsSeenValidator : AbstractValidator<MarkAlertsSeenCommand>
{
    public MarkAlertsSeenValidator()
    {
        RuleFor(x => x.AlertIds).NotNull();
        // Los que enseña la campanita al abrirse: nunca más que los nuevos que devuelve.
        RuleFor(x => x.AlertIds.Count).InclusiveBetween(1, ClubAlerts.NewShown).When(x => x.AlertIds is not null)
            .WithCatalogMessage(ErrorCode.CommonOutOfRange, "Avisos", 1, ClubAlerts.NewShown);
    }
}

// Al abrir la campanita, los avisos nuevos que se han enseñado quedan vistos: el número se va y, la próxima vez, salen en
// «Anteriores». Solo los que se enseñaron (los que lleguen mientras tanto siguen siendo nuevos) y solo los de la cuenta.
internal sealed class MarkAlertsSeenHandler(ICurrentUser currentUser, IAlertStore alerts, TimeProvider clock)
    : ICommandHandler<MarkAlertsSeenCommand, ClubAlertsDto>
{
    public async Task<ClubAlertsDto> Handle(MarkAlertsSeenCommand command, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated) throw new UnauthenticatedException();
        await alerts.MarkSeenAsync(
            currentUser.ClubId, currentUser.PlayerId, currentUser.CoachId, command.AlertIds.Distinct().ToList(), clock.GetUtcNow(), cancellationToken);
        return await ClubAlerts.MineAsync(currentUser, alerts, cancellationToken);
    }
}

internal sealed class MarkAllAlertsReadHandler(ICurrentUser currentUser, IAlertStore alerts, TimeProvider clock)
    : ICommandHandler<MarkAllAlertsReadCommand, ClubAlertsDto>
{
    public async Task<ClubAlertsDto> Handle(MarkAllAlertsReadCommand command, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated) throw new UnauthenticatedException();
        await alerts.MarkAllReadAsync(currentUser.ClubId, currentUser.PlayerId, currentUser.CoachId, clock.GetUtcNow(), cancellationToken);
        return await ClubAlerts.MineAsync(currentUser, alerts, cancellationToken);
    }
}

// Avisos de caducidad: cuando una licencia acaba sin renovarse (la prueba sin contratar o la renovación cancelada), se
// avisa a su dueño (el club, o el jugador o el entrenador de la individual) en su campanita los días antes que diga la
// configuración (15 y 5 por defecto). Solo se crea el aviso del plazo más corto que ya se ha alcanzado, una vez por fecha
// de fin; los que dejan de aplicar (se renueva, caducó, cambió la fecha o, en la individual, ya le cubre su club) se dan
// por resueltos.
internal sealed class LicenseAlertSync(IAlertStore alerts, ILicensingCatalog catalog, IClubStore clubs, ILicenseGate gate, TimeProvider clock)
{
    public async Task<LicenseAlertsSynced> SyncAsync(AccountLicense license, IReadOnlyList<Alert>? holderAlerts, CancellationToken cancellationToken)
    {
        var settings = await catalog.GetAsync(cancellationToken);
        var existing = holderAlerts ?? await alerts.GetForAsync(license.ClubId, license.PlayerId, license.CoachId, cancellationToken);
        var now = clock.GetUtcNow();
        var today = SquadAccess.Today(clock);

        var ending = license.StatusOn(today) != LicenseStatus.Expired && !license.IsRenewing
            && !(license.IsIndividual && await gate.IsCoveredByClubAsync(license.Holder, license.HolderId, cancellationToken));
        var resolved = 0;
        foreach (var alert in existing.Where(a => a.Kind == AlertKind.LicenseExpiring && !a.IsResolved && (!ending || a.DueOn != license.ValidUntil)))
        {
            alert.Resolve(now);
            resolved++;
        }
        if (!ending) return new LicenseAlertsSynced(0, resolved);

        var daysLeft = license.ValidUntil.DayNumber - today.DayNumber;
        var reached = settings.ExpiryAlertDays.Where(d => daysLeft <= d).Order().ToList();
        if (reached.Count == 0) return new LicenseAlertsSynced(0, resolved);

        var key = $"license-expiring:{license.ValidUntil:yyyy-MM-dd}:{reached[0]}";
        if (existing.Any(a => a.Key == key)) return new LicenseAlertsSynced(0, resolved);

        alerts.Add(await RaiseAsync(license, key, daysLeft, now, cancellationToken));
        return new LicenseAlertsSynced(1, resolved);
    }

    private async Task<Alert> RaiseAsync(AccountLicense license, string key, int daysLeft, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var when = daysLeft switch { 0 => "hoy", 1 => "mañana", _ => $"en {daysLeft} días" };
        var end = license.ValidUntil.ToString("dd/MM/yyyy");
        var title = license.IsContracted ? $"Tu licencia acaba {when}" : $"Tu prueba acaba {when}";

        if (license.IsIndividual)
        {
            var tools = license.Holder == LicenseHolder.Coach
                ? "tu biblioteca, tu planificación, tu seguimiento y la previa de los partidos"
                : "tu seguimiento de equipos y jugadores";
            var message = license.IsContracted
                ? $"Tu licencia individual no se renueva y su último día es el {end}. Reactiva la renovación para seguir con {tools}."
                : $"Tu prueba termina el {end}. Contrata tu licencia individual para no perder {tools}; no se cobra nada hasta que acabe.";
            return license.Holder == LicenseHolder.Coach
                ? Alert.ForCoach(license.HolderId, AlertKind.LicenseExpiring, key, title, message, "/licencias", license.ValidUntil, now)
                : Alert.ForPlayer(license.HolderId, AlertKind.LicenseExpiring, key, title, message, "/licencias", license.ValidUntil, now);
        }

        var club = (await clubs.GetByIdAsync(license.HolderId, cancellationToken))?.Name ?? "tu club";
        return Alert.ForClub(license.HolderId, AlertKind.LicenseExpiring, key, title,
            license.IsContracted
                ? $"La licencia de {club} no se renueva y su último día es el {end}. Reactiva la renovación para que tu cuerpo técnico y tus jugadores sigan viendo sus datos."
                : $"La prueba de {club} termina el {end}. Contrata la licencia de club para no perder el acceso a los datos privados de tus equipos; no se cobra nada hasta que acabe.",
            "/licencias", license.ValidUntil, now);
    }
}

// El trabajo de los avisos: repasa cada licencia (de club e individuales) y, en las de club, el espacio de vídeo (recoge lo
// que no pasa por una petición: un vídeo que se comprime, una subida que caduca); y borra los avisos resueltos hace más de
// PurgeAfter (ya no salen en la campanita: solo se enseñan los últimos y los resueltos no cuentan).
internal sealed class SyncLicenseAlertsHandler(
    ILicenseStore licenses,
    IAlertStore alerts,
    IClubStore clubs,
    LicenseAlertSync sync,
    VideoStorageAlerts storageAlerts,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<SyncLicenseAlertsCommand, LicenseAlertsSynced>
{
    public static readonly TimeSpan PurgeAfter = TimeSpan.FromDays(90);

    public async Task<LicenseAlertsSynced> Handle(SyncLicenseAlertsCommand command, CancellationToken cancellationToken)
    {
        var purged = await alerts.DeleteResolvedBeforeAsync(clock.GetUtcNow() - PurgeAfter, cancellationToken);
        var byHolder = (await alerts.GetByKindAsync(AlertKind.LicenseExpiring, cancellationToken)).ToLookup(a => (a.ClubId, a.PlayerId, a.CoachId));
        int raised = 0, resolved = 0;
        foreach (var license in await licenses.GetAllAsync(cancellationToken))
        {
            var result = await sync.SyncAsync(license, byHolder[(license.ClubId, license.PlayerId, license.CoachId)].ToList(), cancellationToken);
            raised += result.Raised;
            resolved += result.Resolved;
            if (license.Holder == LicenseHolder.Club && await clubs.GetByIdAsync(license.HolderId, cancellationToken) is { } club)
            {
                var storage = await storageAlerts.SyncAsync(club, license, cancellationToken);
                raised += storage.Raised;
                resolved += storage.Resolved;
            }
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new LicenseAlertsSynced(raised, resolved, purged);
    }
}
