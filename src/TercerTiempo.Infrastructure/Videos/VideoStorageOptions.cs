using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;

namespace TercerTiempo.Infrastructure.Videos;

// Dónde se guardan los vídeos: siempre en un bucket de Cloudflare R2 (sección Videos:Storage:R2 de
// appsettings.{Entorno}.json del servicio de vídeo, que es el único que toca los archivos). En el servidor solo queda la
// carpeta de trabajo de la compresión (Videos:Directory). La clave de acceso nunca va en el repositorio (user-secrets, o
// TT_R2_ACCESS_KEY_ID y TT_R2_SECRET_ACCESS_KEY del .env, que compose.yaml pasa como Videos__Storage__R2__AccessKeyId y
// Videos__Storage__R2__SecretAccessKey).
public sealed class VideoStorageOptions
{
    public const string SectionName = "Videos:Storage";
    public const string R2Provider = "r2";

    public R2StorageOptions R2 { get; set; } = new();

    // Por qué no se puede arrancar con esta configuración; null si se puede.
    public string? Problem(int chunkSizeMb)
    {
        var r2 = R2;
        if (string.IsNullOrWhiteSpace(r2.ServiceUrl) && string.IsNullOrWhiteSpace(r2.AccountId))
            return "falta Videos:Storage:R2:AccountId, el id de la cuenta de Cloudflare";
        if (!string.IsNullOrWhiteSpace(r2.ServiceUrl) && !Uri.TryCreate(r2.ServiceUrl.Trim(), UriKind.Absolute, out _))
            return "Videos:Storage:R2:ServiceUrl no es una dirección válida";
        if (!string.IsNullOrWhiteSpace(r2.PublicServiceUrl) && !Uri.TryCreate(r2.PublicServiceUrl.Trim(), UriKind.Absolute, out _))
            return "Videos:Storage:R2:PublicServiceUrl no es una dirección válida";
        if (string.IsNullOrWhiteSpace(r2.Bucket)) return "falta Videos:Storage:R2:Bucket, el nombre del bucket";
        if (r2.KeyPrefix() is null)
            return "Videos:Storage:R2:Prefix solo admite minúsculas, números y guiones, con «/» entre carpetas (por ejemplo «fakedatos»)";
        if (string.IsNullOrWhiteSpace(r2.AccessKeyId) || string.IsNullOrWhiteSpace(r2.SecretAccessKey))
            return "faltan Videos:Storage:R2:AccessKeyId y SecretAccessKey, la clave de acceso al bucket (user-secrets o variables de entorno)";
        // R2, como S3, pide que cada parte de una subida por partes mida al menos 5 MiB (menos la última): cada trozo de la
        // subida es una parte.
        if (chunkSizeMb < 5) return "con R2, Videos:ChunkSizeMb tiene que ser de 5 o más (cada trozo es una parte de la subida a R2)";
        return null;
    }
}

// Con una configuración que no vale, el servicio no arranca: mejor eso que descubrirlo al subir el primer vídeo.
internal sealed class VideoStorageOptionsValidator(IOptions<VideoOptions> videos) : IValidateOptions<VideoStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, VideoStorageOptions options) =>
        options.Problem(videos.Value.ChunkSizeMb) is { } problem
            ? ValidateOptionsResult.Fail(problem)
            : ValidateOptionsResult.Success;
}

public sealed class R2StorageOptions
{
    // Id de la cuenta de Cloudflare: la dirección del bucket es https://<cuenta>[.<jurisdicción>].r2.cloudflarestorage.com.
    public string AccountId { get; set; } = "";

    // "eu" para un bucket creado con la jurisdicción de la Unión Europea (los datos no salen de la UE); vacío si no tiene.
    // Se elige al crear el bucket y no se puede cambiar.
    public string Jurisdiction { get; set; } = "eu";

    public string Bucket { get; set; } = "";

    // Carpeta del entorno dentro del bucket (development, fakedatos, pilot): varios entornos pueden compartir uno sin
    // verse. Cada entorno solo lee, lista y borra lo de su carpeta, así que la revisión del almacén de uno nunca toma los
    // vídeos de otro por sobrantes. Vacío: todo el bucket es de este entorno (producción, con su propio bucket).
    public string Prefix { get; set; } = "";

    public string AccessKeyId { get; set; } = "";

    public string SecretAccessKey { get; set; } = "";

    // Solo para probar con otro servidor compatible con S3: la dirección con la que el servicio llega a él y, si el
    // navegador lo ve con otra (otro equipo, otro puerto), la que va en los enlaces firmados.
    public string ServiceUrl { get; set; } = "";

    public string PublicServiceUrl { get; set; } = "";

    // Lo que vale el enlace firmado con el que el navegador ve o descarga un vídeo directamente desde R2: tiene que cubrir un
    // partido entero con pausas (el reproductor pide trozos durante todo ese tiempo).
    public int LinkMinutes { get; set; } = 240;

    // Partes en que se sube a R2 el vídeo comprimido.
    public int PublishPartSizeMb { get; set; } = 64;

    public Uri Endpoint()
    {
        if (!string.IsNullOrWhiteSpace(ServiceUrl)) return new Uri(ServiceUrl.Trim());
        var jurisdiction = string.IsNullOrWhiteSpace(Jurisdiction) ? "" : $".{Jurisdiction.Trim().ToLowerInvariant()}";
        return new Uri($"https://{AccountId.Trim()}{jurisdiction}.r2.cloudflarestorage.com");
    }

    public Uri PublicEndpoint() => string.IsNullOrWhiteSpace(PublicServiceUrl) ? Endpoint() : new Uri(PublicServiceUrl.Trim());

    // Lo que va delante de cada clave («fakedatos/»); "" sin carpeta y null si Prefix no vale.
    public string? KeyPrefix()
    {
        var prefix = (Prefix ?? "").Trim().Trim('/');
        if (prefix.Length == 0) return "";
        return prefix.Length <= 60 && VideoKeys.IsSafe(prefix) && prefix.Split('/').All(part => part.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'z' or '-'))
            ? prefix + "/"
            : null;
    }
}
