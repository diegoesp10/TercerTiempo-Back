using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using StbImageSharp;
using TercerTiempo.Application.Abstractions.Teams;
using TercerTiempo.Infrastructure.Images;

namespace TercerTiempo.Infrastructure.Teams;

// Las miniaturas se hacen la primera vez que se piden y se quedan en memoria. La clave del escudo cambia con cada versión,
// así que nunca hay que invalidarlas. Salen sin el fondo blanco pintado (CrestBackground), también las de los escudos que
// ya son pequeños. SVG y WebP (y lo que no se pueda leer) se sirven tal cual.
internal sealed class CrestThumbnails(ILogger<CrestThumbnails> logger) : ICrestThumbnails, IDisposable
{
    private const int MaxSourceBytes = 8 * 1024 * 1024;
    private const int MaxSourceSide = 4096;

    private static readonly HashSet<string> Decodable = new(StringComparer.OrdinalIgnoreCase) { "image/png", "image/jpeg", "image/gif", "image/bmp" };

    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 32L * 1024 * 1024 });

    public async Task<CrestFile?> GetAsync(string crestKey, int size, Func<CancellationToken, Task<CrestFile?>> openOriginal, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue((crestKey, size), out Thumbnail? cached) && cached is not null) return cached.Open();

        var original = await openOriginal(cancellationToken);
        if (original is null || !Decodable.Contains(original.ContentType)) return original;

        byte[]? bytes;
        await using (original.Content)
        {
            bytes = await ReadUpToAsync(original.Content, MaxSourceBytes, cancellationToken);
        }

        if (bytes is null) return await openOriginal(cancellationToken);

        var thumbnail = Shrink(bytes, size, crestKey) is { } png ? new Thumbnail(png, "image/png") : new Thumbnail(bytes, original.ContentType);
        cache.Set((crestKey, size), thumbnail, new MemoryCacheEntryOptions { Size = thumbnail.Bytes.Length });
        return thumbnail.Open();
    }

    public void Dispose() => cache.Dispose();

    private byte[]? Shrink(byte[] bytes, int size, string crestKey)
    {
        try
        {
            ImageInfo? info;
            using (var probe = new MemoryStream(bytes, writable: false))
            {
                info = ImageInfo.FromStream(probe);
            }

            // Sin cabecera legible o con medidas absurdas (una imagen bomba): el original.
            if (info is not { } header || header.Width <= 0 || header.Height <= 0 || header.Width > MaxSourceSide || header.Height > MaxSourceSide) return null;

            var image = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
            var cleared = CrestBackground.Clear(image.Data, image.Width, image.Height);
            var longest = Math.Max(image.Width, image.Height);

            // Ya pequeño y sin fondo que quitar: el original.
            if (longest <= size && !cleared) return null;

            var (width, height, pixels) = (image.Width, image.Height, image.Data);
            if (longest > size)
            {
                var scale = (double)size / longest;
                width = Math.Max(1, (int)Math.Round(image.Width * scale));
                height = Math.Max(1, (int)Math.Round(image.Height * scale));
                pixels = ImageShrink.AreaAverage(image.Data, image.Width, image.Height, width, height);
            }

            var png = PngEncoder.Encode(pixels, width, height);
            return cleared || png.Length < bytes.Length ? png : null;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "No se pudo hacer la miniatura del escudo {CrestKey}; se sirve el original", crestKey);
            return null;
        }
    }

    private static async Task<byte[]?> ReadUpToAsync(Stream stream, int limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit) return null;
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private sealed record Thumbnail(byte[] Bytes, string ContentType)
    {
        public CrestFile Open() => new(new MemoryStream(Bytes, writable: false), ContentType);
    }
}
