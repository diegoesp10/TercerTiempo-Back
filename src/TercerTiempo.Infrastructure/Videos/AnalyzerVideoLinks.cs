using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Infrastructure.Identity;

namespace TercerTiempo.Infrastructure.Videos;

// Firma HMAC-SHA256 de «vídeo.caducidad» con una subclave sacada de Jwt:Key (HKDF): firma y comprueba el mismo servicio de
// vídeo, y cambiar Jwt:Key invalida los enlaces que hubiera. Sin Jwt:Key (solo en pruebas), una clave al azar por proceso.
internal sealed class AnalyzerVideoLinks : IAnalyzerVideoLinks
{
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("TercerTiempo.AnalyzerVideoLinks.v1");
    private readonly byte[] _key;

    public AnalyzerVideoLinks(IOptions<JwtOptions> jwt)
    {
        var secret = jwt.Value.Key;
        _key = string.IsNullOrEmpty(secret)
            ? RandomNumberGenerator.GetBytes(32)
            : HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret), 32, salt: null, info: Purpose);
    }

    public string Create(Guid videoId, DateTimeOffset expiresAt)
    {
        var expires = expiresAt.ToUnixTimeSeconds();
        return string.Create(CultureInfo.InvariantCulture, $"/media/videos/{videoId}/analysis/download?expires={expires}&signature={Sign(videoId, expires)}");
    }

    public bool IsValid(Guid videoId, long expires, string? signature, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(signature) || signature.Length > 128 || expires < now.ToUnixTimeSeconds()) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(videoId, expires)), Encoding.ASCII.GetBytes(signature));
    }

    private string Sign(Guid videoId, long expires) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{videoId:N}.{expires}"))));
}

// La carpeta del analizador en el disco del servidor (analysis/<vídeo> junto a los vídeos): solo existe si el trabajador de
// análisis escribe en el mismo volumen (FakeDatos, Development) o si es de cuando el servicio de vídeo analizaba él mismo.
internal sealed class VideoAnalysisOutputs(IOptions<VideoOptions> options, ILogger<VideoAnalysisOutputs> logger) : IVideoAnalysisOutputs
{
    public Task DeleteAsync(Guid videoId, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetFullPath(options.Value.Directory), "analysis", videoId.ToString("N"));
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "No se pudo borrar la carpeta del análisis del vídeo {Video}", videoId);
        }
        return Task.CompletedTask;
    }
}
