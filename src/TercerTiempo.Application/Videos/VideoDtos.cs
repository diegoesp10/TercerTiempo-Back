using System.ComponentModel;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos;

public enum VideoAccessLevel
{
    None,

    // Plantilla pública: se puede solicitar el acceso al club.
    Locked,

    Owner,

    // Con un pase del partido que incluye el vídeo.
    Pass,

    // El administrador: lo ve para el mantenimiento de la web, sin pase ni gestionarlo.
    Admin,
}

public sealed record MatchVideoDto(
    Guid Id,
    Guid MatchId,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    VideoPart Part,
    string Title,
    string FileName,
    string ContentType,
    [property: Description("Lo que ocupa el archivo; solo para quien lo subió (null para los demás).")]
    long? SizeBytes,
    DateTimeOffset UploadedAt,
    string UploadedBy,
    VideoAccessLevel Access,
    bool CanWatch,
    bool CanDownload,
    bool CanDelete,
    [property: Description("Uploaded (en cola para comprimir), Processing, Ready o Failed. Se ve y se descarga en todos: hasta Ready se sirve el original.")]
    VideoStatus Status,
    [property: Description("Avance de la compresión en %, mientras está en Processing.")]
    int Progress,
    [property: Description("Lo que ocupaba el archivo subido, cuando se ha sustituido por el comprimido; solo para quien lo subió.")]
    long? OriginalSizeBytes,
    int? DurationSeconds,
    [property: Description("Alto del vídeo en píxeles (1080 = Full HD) cuando se conoce.")]
    int? Height,
    [property: Description("Por qué no se pudo comprimir (solo para el club y el cuerpo técnico).")]
    string? ProcessingError,
    [property: Description("Personas distintas que lo han visto (sin quien lo subió ni el club del equipo), como el contador de YouTube; para quien puede verlo (null si no).")]
    int? Views,
    [property: Description("Puede ver quién lo ha visto (GET /media/videos/{id}/views): la cuenta que lo subió y el club del equipo.")]
    bool CanSeeViewers);

public sealed record VideoTicketDto(Guid VideoId, string Ticket, DateTimeOffset ExpiresAt);

// Content: el archivo, que sirve el servicio de vídeo. Redirect: un enlace firmado del almacén (R2) al que se manda al
// navegador para que lo pida allí directamente; entonces Content va vacío.
public sealed record VideoStreamDto(Stream? Content, string ContentType, string FileName, long Length, Uri? Redirect = null);

public sealed record VideoUpload(string FileName, string ContentType, long Length, Stream Content);

internal static class VideoMapper
{
    // Lo que ocupa el vídeo solo le importa a quien lo subió: a los demás no se les manda.
    public static MatchVideoDto ToDto(
        MatchVideo video, string teamName, string uploadedBy, VideoAccessLevel access, bool canDownload, bool canDelete, bool uploadedByMe,
        int? views, bool canSeeViewers) =>
        new(video.Id, video.MatchId, video.SquadId, video.TeamId, teamName, video.Part, video.Title, video.FileName, video.ContentType,
            uploadedByMe ? video.SizeBytes : null, video.UploadedAt, uploadedBy, access, VideoAccess.CanWatch(access), canDownload, canDelete,
            video.Status, video.ProcessingProgress, uploadedByMe ? video.OriginalSizeBytes : null, video.DurationSeconds, video.Height,
            canDelete ? video.ProcessingError : null, VideoAccess.CanWatch(access) ? views ?? 0 : null, canSeeViewers);

    public static bool UploadedBy(MatchVideo video, Guid? coachId, Guid? clubId) =>
        (video.UploadedByCoachId is { } coach && coach == coachId) || (video.UploadedByClubId is { } club && club == clubId);
}
