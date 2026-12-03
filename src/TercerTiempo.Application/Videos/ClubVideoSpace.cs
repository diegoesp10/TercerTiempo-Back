using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Teams;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos;

public sealed record ClubStorageDto(
    [property: Description("GB que incluye la licencia de club, también durante la prueba. Los GB son decimales (1 GB = 1.000.000.000 bytes), como los factura Cloudflare R2.")]
    int IncludedGb,
    [property: Description("GB de cada ampliación.")]
    int PackGb,
    [property: Description("Ampliaciones contratadas.")]
    int Packs,
    [property: Description("Ampliaciones que quedarán en la próxima renovación si se ha pedido reducirlas.")]
    int? NextPacks,
    [property: Description("Ampliaciones que valen ahora: ninguna en la prueba; con una reducción pedida, las que quedarán.")]
    int PacksInEffect,
    [property: Description("Espacio que vale ahora, en bytes: lo incluido más las ampliaciones.")]
    long LimitBytes,
    [property: Description("Lo que ocupan los vídeos de todos los equipos del club (todas las temporadas) y las subidas en curso, en bytes.")]
    long UsedBytes,
    [property: Description("Lo que queda libre, en bytes (0 si ya está lleno).")]
    long FreeBytes,
    [property: Description("true si ya no cabe nada: hasta liberar espacio o ampliarlo no se pueden subir más vídeos.")]
    bool Full);

public sealed record ClubStorageTeamDto(
    Guid TeamId,
    string TeamName,
    string? TeamCrestUrl,
    int Videos,
    [property: Description("Lo que ocupan los vídeos del equipo, en bytes.")]
    long SizeBytes,
    [property: Description("Lo que tienen reservado sus subidas en curso, en bytes.")]
    long UploadingBytes);

public sealed record ClubStorageVideoDto(
    Guid VideoId,
    Guid MatchId,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    [property: Description("«Local vs Visitante dd-mm-aaaa».")]
    string Title,
    VideoPart Part,
    VideoStatus Status,
    [property: Description("Lo que ocupa ahora en el almacén (comprimido, si ya se ha comprimido), en bytes.")]
    long SizeBytes,
    [property: Description("Lo que ocupaba al subirlo, si se ha comprimido.")]
    long? OriginalSizeBytes,
    DateTimeOffset? KickoffAt,
    DateTimeOffset UploadedAt,
    string UploadedBy);

public sealed record ClubStorageUploadDto(
    Guid UploadId,
    Guid MatchId,
    Guid TeamId,
    string TeamName,
    VideoPart Part,
    [property: Description("Lo que ocupará al terminar: cuenta ya en el espacio del club.")]
    long SizeBytes,
    long ReceivedBytes,
    DateTimeOffset ExpiresAt,
    string UploadedBy);

public sealed record ClubStorageReportDto(
    ClubStorageDto Summary,
    [property: Description("Lo que ocupa cada equipo del club, del que más al que menos.")]
    IReadOnlyList<ClubStorageTeamDto> Teams,
    [property: Description("Cada vídeo del club, del que más ocupa al que menos.")]
    IReadOnlyList<ClubStorageVideoDto> Videos,
    [property: Description("Subidas sin terminar: su tamaño ya está reservado.")]
    IReadOnlyList<ClubStorageUploadDto> Uploads);

public sealed record ClubStorageCheckTeamDto(
    Guid TeamId,
    string TeamName,
    [property: Description("Lo que dice la app que ocupan sus vídeos.")]
    long ExpectedBytes,
    [property: Description("Lo que ocupan sus archivos en Cloudflare R2.")]
    long StoredBytes);

public sealed record ClubStorageCheckIssueDto(
    Guid VideoId,
    string Title,
    string TeamName,
    long ExpectedBytes,
    [property: Description("Lo que mide el archivo en el almacén; null si no está.")]
    long? StoredBytes);

public sealed record ClubStorageCheckDto(
    [property: Description("Dónde se guardan los vídeos (r2 = Cloudflare R2).")]
    string Provider,
    int Videos,
    [property: Description("Vídeos cuyo archivo está en el almacén y mide lo mismo que dice la app.")]
    int Matching,
    [property: Description("Lo que ocupan en el almacén los archivos de los vídeos del club.")]
    long StoredBytes,
    IReadOnlyList<ClubStorageCheckTeamDto> Teams,
    [property: Description("Vídeos cuyo archivo no está en el almacén.")]
    IReadOnlyList<ClubStorageCheckIssueDto> Missing,
    [property: Description("Vídeos cuyo archivo mide distinto de lo que dice la app.")]
    IReadOnlyList<ClubStorageCheckIssueDto> SizeMismatch,
    [property: Description("Archivos de la carpeta del club que no son de ningún vídeo (restos de más de un día): no cuentan en su espacio y los revisa el administrador.")]
    int ExtraFiles,
    long ExtraBytes,
    DateTimeOffset CheckedAt);

// Espacio de vídeo de un club: lo que incluye su licencia más las ampliaciones, y lo que ocupan los vídeos de todos sus
// equipos (todas las temporadas) más lo que reservan las subidas que siguen abiertas. La app es la única que escribe en
// el almacén, así que la cuenta sale de la base; la comprobación con R2 está aparte (CheckClubStorageHandler).
internal sealed class ClubVideoSpace(IMatchVideoStore videos, IVideoUploadStore uploads, ILicensingCatalog catalog, TimeProvider clock)
{
    public async Task<long> UsedBytesAsync(Club club, CancellationToken cancellationToken)
    {
        var teamIds = TeamIds(club);
        var stored = (await videos.SizeByTeamAsync(teamIds, cancellationToken)).Values.Sum();
        var reserved = (await uploads.GetOpenByTeamsAsync(teamIds, clock.GetUtcNow(), cancellationToken)).Sum(u => u.Session.SizeBytes);
        return stored + reserved;
    }

    public async Task<ClubStorageDto> DescribeAsync(Club club, AccountLicense license, CancellationToken cancellationToken) =>
        Summary(license, await catalog.GetAsync(cancellationToken), await UsedBytesAsync(club, cancellationToken));

    public static ClubStorageDto Summary(AccountLicense license, LicensingSettings settings, long usedBytes)
    {
        var limit = license.StorageLimitBytes(settings.IncludedStorageGb, settings.StoragePackGb);
        return new ClubStorageDto(
            settings.IncludedStorageGb, settings.StoragePackGb, license.StoragePacks, license.NextStoragePacks, license.StoragePacksInEffect,
            limit, usedBytes, Math.Max(0, limit - usedBytes), usedBytes >= limit);
    }

    // Un vídeo nuevo tiene que caber entero en lo que queda (con lo que ya reservan las otras subidas).
    public async Task EnsureRoomAsync(Club club, AccountLicense license, long sizeBytes, CancellationToken cancellationToken)
    {
        var space = await DescribeAsync(club, license, cancellationToken);
        if (sizeBytes > space.FreeBytes) throw Full(sizeBytes, space);
    }

    public static ConflictException Full(long sizeBytes, ClubStorageDto space) =>
        new(ErrorCode.VideoClubStorageFull, StorageUnits.Text(sizeBytes), StorageUnits.Text(space.FreeBytes), StorageUnits.Text(space.LimitBytes));

    // El espacio contando ya un vídeo que se acaba de aceptar (su subida reserva su tamaño desde que empieza).
    public static ClubStorageDto With(ClubStorageDto space, long addedBytes)
    {
        var used = space.UsedBytes + addedBytes;
        return space with { UsedBytes = used, FreeBytes = Math.Max(0, space.LimitBytes - used), Full = used >= space.LimitBytes };
    }

    // Reducir el espacio: lo que ya ocupa el club tiene que caber en lo que quedaría.
    public async Task EnsureFitsAsync(Club club, LicensingSettings settings, int storagePacks, CancellationToken cancellationToken)
    {
        var limit = StorageUnits.Gb(settings.IncludedStorageGb + (long)storagePacks * settings.StoragePackGb);
        var used = await UsedBytesAsync(club, cancellationToken);
        if (used > limit)
            throw new ConflictException(ErrorCode.LicenseStorageTooSmall, StorageUnits.Text(used), StorageUnits.Text(limit));
    }

    public static IReadOnlyCollection<Guid> TeamIds(Club club) => club.Teams.Select(t => t.TeamId).Distinct().ToList();
}

// El club de un vídeo que se acaba de aceptar y su espacio contando ya ese vídeo: con eso, quien lo guarda pone al día los
// avisos de espacio en el mismo guardado.
internal sealed record ClubVideoRoom(Club Club, ClubStorageDto SpaceAfter);

internal static class ClubVideoSpaceGuard
{
    // Antes de aceptar un vídeo de una plantilla: el club de su equipo, con su licencia, tiene que tener sitio. Si no lo
    // tiene, se avisa al club (es quien puede ampliarlo, aunque suba su cuerpo técnico) antes de rechazarlo.
    public static async Task<ClubVideoRoom> EnsureRoomAsync(
        Squad squad, long sizeBytes, IClubStore clubs, ILicenseGate gate, ClubVideoSpace space, VideoStorageAlerts storageAlerts,
        IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var club = await clubs.GetByTeamAsync(squad.TeamId, cancellationToken)
            ?? throw new ConflictException(ErrorCode.VideoClubRequired);
        var license = await gate.EnsureForClubAsync(club, cancellationToken);
        var summary = await space.DescribeAsync(club, license, cancellationToken);
        if (sizeBytes > summary.FreeBytes)
        {
            await storageAlerts.RefusedAsync(club, summary, sizeBytes, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            throw ClubVideoSpace.Full(sizeBytes, summary);
        }
        return new ClubVideoRoom(club, ClubVideoSpace.With(summary, sizeBytes));
    }
}

// El espacio del club de una plantilla, para el cuerpo técnico que va a subir un vídeo.
public sealed record GetSquadVideoSpaceQuery(Guid SquadId) : IQuery<ClubStorageDto>;

internal sealed class GetSquadVideoSpaceHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    ILicenseGate gate,
    ClubVideoSpace space,
    TimeProvider clock) : IQueryHandler<GetSquadVideoSpaceQuery, ClubStorageDto>
{
    public async Task<ClubStorageDto> Handle(GetSquadVideoSpaceQuery query, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, query.SquadId, clock, cancellationToken);
        var club = await clubs.GetByTeamAsync(squad.TeamId, cancellationToken)
            ?? throw new ConflictException(ErrorCode.VideoClubRequired);
        return await space.DescribeAsync(club, await gate.EnsureForClubAsync(club, cancellationToken), cancellationToken);
    }
}

// El espacio del club con el detalle: cada equipo, cada vídeo y las subidas en curso. Solo la cuenta del club.
public sealed record GetClubStorageQuery : IQuery<ClubStorageReportDto>;

internal sealed class GetClubStorageHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate gate,
    ITeamStore teams,
    IMatchStore matches,
    ICoachStore coaches,
    IMatchVideoStore videos,
    IVideoUploadStore uploads,
    ILicensingCatalog catalog,
    TimeProvider clock) : IQueryHandler<GetClubStorageQuery, ClubStorageReportDto>
{
    public async Task<ClubStorageReportDto> Handle(GetClubStorageQuery query, CancellationToken cancellationToken)
    {
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
        var license = await gate.EnsureForClubAsync(club, cancellationToken);
        var teamIds = ClubVideoSpace.TeamIds(club);

        var list = await videos.GetByTeamsAsync(teamIds, cancellationToken);
        var open = await uploads.GetOpenByTeamsAsync(teamIds, clock.GetUtcNow(), cancellationToken);
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id);
        var kickoffs = list.Count == 0
            ? new Dictionary<Guid, DateTimeOffset>()
            : (await matches.GetByIdsAsync(list.Select(v => v.MatchId).Distinct(), cancellationToken)).ToDictionary(m => m.Id, m => m.KickoffAt);
        var coachIds = list.Select(v => v.UploadedByCoachId).Concat(open.Select(u => u.Session.CoachId)).OfType<Guid>().Distinct().ToList();
        var coachNames = coachIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await coaches.GetByIdsAsync(coachIds, cancellationToken)).ToDictionary(c => c.Id, c => c.DisplayName);

        string TeamName(Guid id) => teamMap.TryGetValue(id, out var team) ? team.Name : "Equipo";
        string Uploader(Guid? coachId) => coachId is { } id && coachNames.TryGetValue(id, out var name) ? name : club.Name;

        var videoRows = list
            .OrderByDescending(v => v.SizeBytes).ThenByDescending(v => v.UploadedAt)
            .Select(v => new ClubStorageVideoDto(
                v.Id, v.MatchId, v.SquadId, v.TeamId, TeamName(v.TeamId), v.Title, v.Part, v.Status, v.SizeBytes, v.OriginalSizeBytes,
                kickoffs.TryGetValue(v.MatchId, out var kickoff) ? kickoff : null, v.UploadedAt, Uploader(v.UploadedByCoachId)))
            .ToList();
        var uploadRows = open
            .OrderBy(u => u.Session.CreatedAt)
            .Select(u => new ClubStorageUploadDto(
                u.Session.Id, u.Session.MatchId, u.TeamId, TeamName(u.TeamId), u.Session.Part, u.Session.SizeBytes, u.Session.ReceivedBytes,
                u.Session.ExpiresAt, Uploader(u.Session.CoachId)))
            .ToList();
        var teamRows = teamIds
            .Select(id => new ClubStorageTeamDto(
                id, TeamName(id), teamMap.TryGetValue(id, out var team) ? team.CrestLink() : null,
                list.Count(v => v.TeamId == id), list.Where(v => v.TeamId == id).Sum(v => v.SizeBytes),
                open.Where(u => u.TeamId == id).Sum(u => u.Session.SizeBytes)))
            .OrderByDescending(t => t.SizeBytes + t.UploadingBytes).ThenBy(t => t.TeamName, StringComparer.CurrentCulture)
            .ToList();

        var used = list.Sum(v => v.SizeBytes) + open.Sum(u => u.Session.SizeBytes);
        var summary = ClubVideoSpace.Summary(license, await catalog.GetAsync(cancellationToken), used);
        return new ClubStorageReportDto(summary, teamRows, videoRows, uploadRows);
    }
}

// Comprueba con el almacén (Cloudflare R2) lo que ocupa de verdad cada equipo del club: lista la carpeta de sus vídeos y
// la cruza con la base. Solo la cuenta del club; no enseña las claves del almacén.
public sealed record CheckClubStorageCommand : ICommand<ClubStorageCheckDto>;

internal sealed class CheckClubStorageHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ITeamStore teams,
    IMatchVideoStore videos,
    IVideoUploadStore uploads,
    IVideoStorage storage,
    TimeProvider clock) : ICommandHandler<CheckClubStorageCommand, ClubStorageCheckDto>
{
    public async Task<ClubStorageCheckDto> Handle(CheckClubStorageCommand command, CancellationToken cancellationToken)
    {
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
        var teamIds = ClubVideoSpace.TeamIds(club);
        var list = await videos.GetByTeamsAsync(teamIds, cancellationToken);
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id);
        string TeamName(Guid id) => teamMap.TryGetValue(id, out var team) ? team.Name : "Equipo";

        // Las carpetas donde están los archivos de sus vídeos (una por club; más si cambió de nombre).
        var folders = list
            .Select(v => v.StorageKey.LastIndexOf('/') is var slash and > 0 ? v.StorageKey[..slash] : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var files = new Dictionary<string, StoredVideoObject>(StringComparer.Ordinal);
        foreach (var folder in folders)
            await foreach (var file in storage.ListFolderAsync(folder, cancellationToken))
                files[file.Key] = file;

        var known = await AdminVideoStorage.KnownKeysAsync(list, uploads, cancellationToken);
        var now = clock.GetUtcNow();
        var missing = new List<ClubStorageCheckIssueDto>();
        var mismatch = new List<ClubStorageCheckIssueDto>();
        var storedByTeam = new Dictionary<Guid, long>();
        foreach (var video in list.OrderByDescending(v => v.UploadedAt))
        {
            if (!files.TryGetValue(video.StorageKey, out var file))
            {
                missing.Add(new ClubStorageCheckIssueDto(video.Id, video.Title, TeamName(video.TeamId), video.SizeBytes, null));
                continue;
            }
            storedByTeam[video.TeamId] = storedByTeam.GetValueOrDefault(video.TeamId) + file.SizeBytes;
            if (file.SizeBytes != video.SizeBytes)
                mismatch.Add(new ClubStorageCheckIssueDto(video.Id, video.Title, TeamName(video.TeamId), video.SizeBytes, file.SizeBytes));
        }
        var extras = files.Values.Where(f => !known.Contains(f.Key) && AdminVideoStorage.OldEnough(f, now)).ToList();

        var teamRows = teamIds
            .Select(id => new ClubStorageCheckTeamDto(id, TeamName(id), list.Where(v => v.TeamId == id).Sum(v => v.SizeBytes), storedByTeam.GetValueOrDefault(id)))
            .OrderByDescending(t => t.StoredBytes).ThenBy(t => t.TeamName, StringComparer.CurrentCulture)
            .ToList();
        return new ClubStorageCheckDto(
            storage.Info.Provider, list.Count, list.Count - missing.Count - mismatch.Count, storedByTeam.Values.Sum(), teamRows, missing, mismatch,
            extras.Count, extras.Sum(f => f.SizeBytes), now);
    }
}
