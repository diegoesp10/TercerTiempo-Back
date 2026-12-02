using System.Runtime.CompilerServices;

namespace TercerTiempo.Application.Abstractions.Videos;

// Dónde se guardan los archivos de los vídeos: un bucket de Cloudflare R2 (Videos:Storage:R2), dentro de la carpeta del
// entorno. En el servidor solo queda la carpeta de trabajo de la compresión.
// La clave de cada archivo lleva carpeta y nombre legibles (clubs/cd-vallobin/2026-11-30-vallobin-vs-astur-1a2b3c4d5e6f.mp4)
// para que el almacén se pueda revisar a mano; el sufijo al azar hace que dos archivos nunca se pisen.
public interface IVideoStorage
{
    VideoStorageInfo Info { get; }

    Task<string> SaveAsync(Stream content, long length, VideoObjectName name, string contentType, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);

    // Subida por trozos. La clave de la subida ya lleva la del archivo final, que no cambia al cerrarla.
    Task<string> BeginUploadAsync(VideoObjectName name, string contentType, CancellationToken cancellationToken);

    Task<long> AppendUploadAsync(string uploadKey, int chunkIndex, Stream chunk, long offset, long length, CancellationToken cancellationToken);

    // Comprueba que el archivo mide expectedBytes antes de darlo por bueno.
    Task<string> CommitUploadAsync(string uploadKey, long expectedBytes, CancellationToken cancellationToken);

    Task DiscardUploadAsync(string uploadKey, CancellationToken cancellationToken);

    // Enlace firmado para que el navegador pida el archivo directamente al almacén, sin pasar por el servicio de vídeo;
    // null si el almacén no los da (solo los dobles de las pruebas): entonces lo sirve el servicio.
    Task<Uri?> DirectLinkAsync(string storageKey, VideoLink link, CancellationToken cancellationToken);

    // Compresión: ffmpeg trabaja con archivos del disco. En R2 la copia se baja a la carpeta de trabajo y se borra al
    // soltarla; en disco es el propio archivo.
    Task<VideoLocalCopy> LocalCopyAsync(string storageKey, CancellationToken cancellationToken);

    // Enlace firmado para que ffmpeg lea el original sin bajarlo entero (al mirar qué es y probar si comprimirlo merece la
    // pena); null si el almacén no los da (los dobles de las pruebas): entonces se usa la copia local.
    Task<Uri?> ProcessingLinkAsync(string storageKey, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult<Uri?>(null);

    string NewWorkFile(string extension);

    // Suelta un archivo de trabajo que no se guarda (un comprimido que ocupaba más que el original). Si no se puede borrar
    // ahora, lo quita CleanWork al arrancar.
    void DiscardWorkFile(string workFile)
    {
        try
        {
            File.Delete(workFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Guarda el archivo de trabajo como uno más del almacén (y lo quita de la carpeta de trabajo); devuelve su clave.
    Task<string> PublishAsync(string workFile, VideoObjectName name, string contentType, CancellationToken cancellationToken);

    // Restos de compresiones que no acabaron (el servicio se paró a medias); devuelve cuántos ha borrado.
    int CleanWork();

    // Todo lo guardado, sin las subidas a medias ni la carpeta de trabajo: para la revisión del administrador.
    IAsyncEnumerable<StoredVideoObject> ListAsync(CancellationToken cancellationToken);

    // Lo guardado dentro de una carpeta (la de los vídeos de un club, tal como empieza su clave). Por defecto filtra el
    // listado entero; R2 pide solo esa carpeta.
    async IAsyncEnumerable<StoredVideoObject> ListFolderAsync(string folder, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var prefix = folder.TrimEnd('/') + "/";
        await foreach (var item in ListAsync(cancellationToken))
            if (item.Key.StartsWith(prefix, StringComparison.Ordinal))
                yield return item;
    }
}

// Carpeta (clubs/cd-vallobin), nombre sin extensión (2026-11-30-vallobin-vs-astur) y extensión (.mp4).
public sealed record VideoObjectName(string Folder, string Stem, string Extension);

// Con DownloadFileName el navegador lo guarda como archivo con ese nombre; sin él, lo reproduce.
public sealed record VideoLink(string ContentType, string? DownloadFileName);

public sealed record StoredVideoObject(string Key, long SizeBytes, DateTimeOffset LastModified);

// Provider: disk o r2. Location: la carpeta del servidor o el bucket.
public sealed record VideoStorageInfo(string Provider, string Location, bool DirectLinks);

public sealed class VideoLocalCopy(string path, Func<ValueTask>? release = null) : IAsyncDisposable
{
    public string Path { get; } = path;

    public ValueTask DisposeAsync() => release?.Invoke() ?? ValueTask.CompletedTask;
}

public sealed record PaymentRequest(Guid PayerUserId, int AmountCents, string Currency, string Description);

public sealed record PaymentResult(bool Succeeded, string Reference, string? Error);

public interface IPaymentGateway
{
    string ProviderName { get; }
    Task<PaymentResult> ChargeAsync(PaymentRequest request, CancellationToken cancellationToken);
}

// El reproductor y la descarga no pueden mandar el JWT: piden el archivo con un ticket que se emite tras comprobar el
// acceso. El ticket sigue valiendo mientras se use (un partido entero son 90 minutos de peticiones por rangos), con un tope.
public interface IVideoTickets
{
    (string Ticket, DateTimeOffset ExpiresAt) Issue(Guid videoId, Guid userId, bool download = false);

    VideoPlaybackGrant? Resolve(string ticket);
}

// IssuedAt: cuándo se emitió; una visualización no puede llegar antes de que haya dado tiempo a reproducir unos segundos.
public sealed record VideoPlaybackGrant(Guid VideoId, bool Download, Guid UserId, DateTimeOffset IssuedAt);

public sealed class VideoOptions
{
    public const string SectionName = "Videos";

    public string Directory { get; set; } = "data/videos";

    // Un partido entero a 1080p desde un móvil o una cámara ronda los 6 GB; se deja margen para grabaciones de más calidad.
    public int MaxSizeMb { get; set; } = 20480;

    public int ChunkSizeMb { get; set; } = 16;

    // Horas sin recibir trozos tras las que caduca una subida.
    public int UploadExpiryHours { get; set; } = 24;

    // Sin valor por defecto: al enlazar la configuración, .NET añade los elementos de appsettings a los que ya hubiera.
    public string[] AllowedContentTypes { get; set; } = [];

    // Minutos sin usarse tras los que caduca un ticket, y horas como máximo aunque se siga usando.
    public int TicketMinutes { get; set; } = 30;

    public int TicketMaxHours { get; set; } = 4;

    public int DownloadTicketMinutes { get; set; } = 15;

    // Una visualización cuenta tras reproducir unos segundos: la web la manda a los 10 s de vídeo, que a velocidad doble
    // son 5 s. Antes de esos segundos desde el ticket, la API no la apunta.
    public int ViewMinSeconds { get; set; } = 5;

    // Volver a ver el vídeo dentro de estos minutos desde la última vez es la misma vez (recargar, seguir al rato).
    public int ViewRepeatMinutes { get; set; } = 30;

    public long MaxSizeBytes => (long)MaxSizeMb * 1024 * 1024;

    public int ChunkSizeBytes => ChunkSizeMb * 1024 * 1024;
}
