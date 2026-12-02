using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos;

public sealed record VideoStorageInfoDto(
    [property: Description("disk (el disco del servidor) o r2 (Cloudflare R2).")] string Provider,
    [property: Description("La carpeta del servidor o el bucket de R2.")] string Location,
    [property: Description("El navegador pide el archivo directamente al almacén con un enlace firmado (R2).")] bool DirectLinks);

public sealed record AdminVideoDto(
    Guid Id,
    Guid MatchId,
    Guid SquadId,
    [property: Description("«Local vs Visitante dd-mm-aaaa», con la parte si va en dos.")] string Title,
    [property: Description("Club con cuenta del equipo que lo subió; null si el equipo no es de ningún club.")] string? ClubName,
    string TeamName,
    [property: Description("Quién lo subió: el técnico o el club.")] string UploadedBy,
    VideoPart Part,
    [property: Description("video/mp4 o video/webm (el original, hasta que se comprime).")] string ContentType,
    VideoStatus Status,
    int Progress,
    [property: Description("Lo que ocupa ahora en el almacén.")] long SizeBytes,
    [property: Description("Lo que ocupaba al subirlo, si se ha sustituido por el comprimido.")] long? OriginalSizeBytes,
    int? DurationSeconds,
    int? Height,
    DateTimeOffset UploadedAt,
    [property: Description("Personas distintas que lo han visto.")] int Views,
    [property: Description("Estado del análisis del Ojeador (Pending, Running, Ready, Failed, Cancelled, Paused); null si nunca se pidió.")] VideoAnalysisStatus? Analysis,
    [property: Description("Clave del archivo en el almacén: la ruta dentro de la carpeta de vídeos o del bucket.")] string StorageKey,
    string? ProcessingError);

public sealed record AdminVideosDto(
    VideoStorageInfoDto Storage,
    IReadOnlyList<AdminVideoDto> Videos,
    [property: Description("Lo que ocupan los vídeos publicados.")] long TotalBytes,
    [property: Description("Lo que se ha ahorrado al comprimir (lo que ocupaban al subirlos menos lo que ocupan ahora).")] long SavedBytes,
    [property: Description("Subidas por trozos sin cerrar: aún no son vídeos.")] int UploadsInProgress,
    [property: Description("Bytes recibidos de esas subidas.")] long UploadBytes,
    [property: Description("Bytes libres del disco donde se guardan; null en R2, que no tiene tope.")] long? AvailableBytes);

// Todos los vídeos de la web, con su club, quién lo subió, lo que ocupan y dónde está cada archivo. Solo el administrador.
public sealed record ListAdminVideosQuery : IQuery<AdminVideosDto>;

internal sealed class ListAdminVideosHandler(
    ICurrentUser currentUser,
    IMatchVideoStore videos,
    IVideoUploadStore uploads,
    IMatchVideoViewStore views,
    IMatchVideoAnalysisStore analyses,
    ITeamStore teams,
    IClubStore clubs,
    ICoachStore coaches,
    IVideoStorage storage) : IQueryHandler<ListAdminVideosQuery, AdminVideosDto>
{
    public async Task<AdminVideosDto> Handle(ListAdminVideosQuery query, CancellationToken cancellationToken)
    {
        AdminVideoStorage.EnsureAdmin(currentUser);

        var list = await videos.GetAllAsync(cancellationToken);
        var pending = await uploads.GetAllAsync(cancellationToken);
        var available = await storage.AvailableBytesAsync(cancellationToken);
        var info = AdminVideoStorage.Info(storage);

        if (list.Count == 0)
            return new AdminVideosDto(info, [], 0, 0, pending.Count, pending.Sum(u => u.ReceivedBytes), available);

        var ids = list.Select(v => v.Id).ToList();
        var teamIds = list.Select(v => v.TeamId).Distinct().ToList();
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id, t => t.Name);
        var teamClubs = await clubs.GetByTeamsAsync(teamIds, cancellationToken);
        var uploaderClubs = (await clubs.GetByIdsAsync(list.Where(v => v.UploadedByClubId != null).Select(v => v.UploadedByClubId!.Value).Distinct(), cancellationToken))
            .ToDictionary(c => c.Id, c => c.Name);
        var coachMap = (await coaches.GetByIdsAsync(list.Where(v => v.UploadedByCoachId != null).Select(v => v.UploadedByCoachId!.Value).Distinct(), cancellationToken))
            .ToDictionary(c => c.Id, c => c.DisplayName);
        var counts = await views.CountByVideosAsync(ids, cancellationToken);
        var analysisMap = (await analyses.GetByVideosAsync(ids, cancellationToken))
            .GroupBy(a => a.VideoId)
            .ToDictionary(g => g.Key, g => g.First().Status);

        var rows = list
            .OrderByDescending(v => v.UploadedAt)
            .Select(v => new AdminVideoDto(
                v.Id, v.MatchId, v.SquadId, v.Title,
                teamClubs.FirstOrDefault(c => c.Manages(v.TeamId))?.Name,
                teamMap.GetValueOrDefault(v.TeamId, "Equipo"),
                v.UploadedByCoachId is { } coach ? coachMap.GetValueOrDefault(coach, "Cuerpo técnico")
                    : v.UploadedByClubId is { } club ? uploaderClubs.GetValueOrDefault(club, "Club") : "Equipo",
                v.Part, v.ContentType, v.Status, v.ProcessingProgress, v.SizeBytes, v.OriginalSizeBytes, v.DurationSeconds, v.Height, v.UploadedAt,
                counts.GetValueOrDefault(v.Id), analysisMap.TryGetValue(v.Id, out var status) ? status : null,
                v.StorageKey, v.ProcessingError))
            .ToList();

        var saved = list.Where(v => v.OriginalSizeBytes is not null).Sum(v => Math.Max(0, v.OriginalSizeBytes!.Value - v.SizeBytes));
        return new AdminVideosDto(info, rows, list.Sum(v => v.SizeBytes), saved, pending.Count, pending.Sum(u => u.ReceivedBytes), available);
    }
}

public sealed record StoredVideoFileDto(
    string Key,
    long SizeBytes,
    DateTimeOffset LastModified,
    [property: Description("Ya se puede borrar: lleva más de 24 horas sin vídeo. Uno más reciente puede ser una compresión o una subida que está acabando.")] bool CanDelete);

public sealed record MissingVideoFileDto(Guid VideoId, Guid MatchId, string Title, string StorageKey, DateTimeOffset UploadedAt);

public sealed record VideoStorageCheckDto(
    VideoStorageInfoDto Storage,
    [property: Description("Archivos que hay en el almacén (sin las subidas a medias ni la carpeta de trabajo).")] int Files,
    long FilesBytes,
    [property: Description("Archivos sin ningún vídeo publicado: borrados que no se pudieron quitar, originales que quedaron tras comprimir, compresiones cortadas.")] IReadOnlyList<StoredVideoFileDto> Orphans,
    long OrphanBytes,
    [property: Description("Vídeos publicados cuyo archivo no está en el almacén.")] IReadOnlyList<MissingVideoFileDto> Missing,
    DateTimeOffset CheckedAt);

// Cruza lo que hay en el almacén con los vídeos de la base. Recorre el almacén entero: en R2 son unas pocas peticiones por
// cada mil archivos.
public sealed record CheckVideoStorageQuery : IQuery<VideoStorageCheckDto>;

internal sealed class CheckVideoStorageHandler(
    ICurrentUser currentUser,
    IMatchVideoStore videos,
    IVideoUploadStore uploads,
    IVideoStorage storage,
    TimeProvider clock) : IQueryHandler<CheckVideoStorageQuery, VideoStorageCheckDto>
{
    public async Task<VideoStorageCheckDto> Handle(CheckVideoStorageQuery query, CancellationToken cancellationToken)
    {
        AdminVideoStorage.EnsureAdmin(currentUser);

        var list = await videos.GetAllAsync(cancellationToken);
        var known = await AdminVideoStorage.KnownKeysAsync(list, uploads, cancellationToken);
        var now = clock.GetUtcNow();

        var files = new List<StoredVideoObject>();
        await foreach (var file in storage.ListAsync(cancellationToken))
            files.Add(file);

        var stored = files.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var orphans = files
            .Where(f => !known.Contains(f.Key))
            .OrderByDescending(f => f.SizeBytes)
            .Select(f => new StoredVideoFileDto(f.Key, f.SizeBytes, f.LastModified, AdminVideoStorage.OldEnough(f, now)))
            .ToList();
        var missing = list
            .Where(v => !stored.Contains(v.StorageKey))
            .OrderByDescending(v => v.UploadedAt)
            .Select(v => new MissingVideoFileDto(v.Id, v.MatchId, v.Title, v.StorageKey, v.UploadedAt))
            .ToList();

        return new VideoStorageCheckDto(AdminVideoStorage.Info(storage), files.Count, files.Sum(f => f.SizeBytes), orphans,
            orphans.Sum(o => o.SizeBytes), missing, now);
    }
}

public sealed record DeleteOrphanVideoFilesResultDto(
    int Deleted,
    long FreedBytes,
    [property: Description("Claves que no se han borrado: ya no estaban, ahora tienen vídeo o son de las últimas 24 horas.")] IReadOnlyList<string> Skipped);

// Borra archivos sobrantes del almacén. Cada clave se vuelve a comprobar en el momento: tiene que estar en el almacén, sin
// ningún vídeo ni subida que la use y con más de 24 horas; las demás se saltan.
public sealed record DeleteOrphanVideoFilesCommand(IReadOnlyList<string> Keys) : ICommand<DeleteOrphanVideoFilesResultDto>;

internal sealed class DeleteOrphanVideoFilesValidator : AbstractValidator<DeleteOrphanVideoFilesCommand>
{
    public DeleteOrphanVideoFilesValidator()
    {
        RuleFor(c => c.Keys).NotEmpty().Must(k => k.Count <= DeleteOrphanVideoFilesHandler.MaxKeys);
        RuleForEach(c => c.Keys).NotEmpty().MaximumLength(1024);
    }
}

internal sealed class DeleteOrphanVideoFilesHandler(
    ICurrentUser currentUser,
    IMatchVideoStore videos,
    IVideoUploadStore uploads,
    IVideoStorage storage,
    TimeProvider clock) : ICommandHandler<DeleteOrphanVideoFilesCommand, DeleteOrphanVideoFilesResultDto>
{
    internal const int MaxKeys = 500;

    public async Task<DeleteOrphanVideoFilesResultDto> Handle(DeleteOrphanVideoFilesCommand command, CancellationToken cancellationToken)
    {
        AdminVideoStorage.EnsureAdmin(currentUser);

        var asked = command.Keys.Distinct(StringComparer.Ordinal).Take(MaxKeys).ToHashSet(StringComparer.Ordinal);
        var known = await AdminVideoStorage.KnownKeysAsync(await videos.GetAllAsync(cancellationToken), uploads, cancellationToken);
        var now = clock.GetUtcNow();

        var deletable = new List<StoredVideoObject>();
        await foreach (var file in storage.ListAsync(cancellationToken))
        {
            if (asked.Contains(file.Key) && !known.Contains(file.Key) && AdminVideoStorage.OldEnough(file, now))
                deletable.Add(file);
        }

        var deleted = new List<StoredVideoObject>();
        foreach (var file in deletable)
        {
            await storage.DeleteAsync(file.Key, cancellationToken);
            deleted.Add(file);
        }

        var done = deleted.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        return new DeleteOrphanVideoFilesResultDto(deleted.Count, deleted.Sum(f => f.SizeBytes),
            command.Keys.Distinct(StringComparer.Ordinal).Where(k => !done.Contains(k)).ToList());
    }
}

internal static class AdminVideoStorage
{
    // Entre publicar el comprimido (o cerrar una subida) y guardar el vídeo en la base pasan segundos; un día de margen
    // deja fuera cualquier archivo que alguien esté a punto de usar.
    public static readonly TimeSpan MinOrphanAge = TimeSpan.FromHours(24);

    public static void EnsureAdmin(ICurrentUser currentUser)
    {
        if (!currentUser.IsAdmin) throw new ForbiddenException(ErrorCode.AuthForbidden);
    }

    public static VideoStorageInfoDto Info(IVideoStorage storage) =>
        new(storage.Info.Provider, storage.Info.Location, storage.Info.DirectLinks);

    public static bool OldEnough(StoredVideoObject file, DateTimeOffset now) => now - file.LastModified >= MinOrphanAge;

    // Las claves que usa algo: los vídeos publicados y el archivo final de las subidas sin cerrar (la clave de la subida
    // lleva delante la del archivo, separada por «|»).
    public static async Task<HashSet<string>> KnownKeysAsync(IReadOnlyList<MatchVideo> list, IVideoUploadStore uploads, CancellationToken cancellationToken)
    {
        var known = list.Select(v => v.StorageKey).ToHashSet(StringComparer.Ordinal);
        foreach (var upload in await uploads.GetAllAsync(cancellationToken))
        {
            known.Add(upload.StorageKey);
            var bar = upload.StorageKey.IndexOf('|');
            if (bar > 0) known.Add(upload.StorageKey[..bar]);
        }
        return known;
    }
}
