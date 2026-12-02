using System.Security.Cryptography;
using TercerTiempo.Application.Abstractions.Videos;

namespace TercerTiempo.Infrastructure.Videos;

// Claves de los archivos de vídeo: carpeta/nombre-sufijo.ext, solo con a-z, 0-9, guiones y barras. Las antiguas (sin
// carpeta, un id seguido de la extensión) siguen valiendo.
internal static class VideoKeys
{
    // Carpetas del disco que no son vídeos guardados: subidas a medias y compresiones en marcha.
    public const string UploadsFolder = "uploads";
    public const string WorkFolder = "processing";

    private const int MaxKeyLength = 400;

    public static string New(VideoObjectName name)
    {
        var folder = Clean(name.Folder, allowSlash: true);
        var stem = Clean(name.Stem, allowSlash: false);
        if (stem.Length == 0) stem = "video";
        var extension = Extension(name.Extension);
        var suffix = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

        var room = MaxKeyLength - folder.Length - suffix.Length - extension.Length - 2;
        if (stem.Length > room) stem = stem[..Math.Max(1, room)].TrimEnd('-');
        return folder.Length == 0 ? $"{stem}-{suffix}{extension}" : $"{folder}/{stem}-{suffix}{extension}";
    }

    // Una clave que se puede usar como ruta relativa sin salirse de la carpeta (ni .., ni rutas absolutas, ni barras
    // invertidas) y que no apunta a las carpetas internas del disco.
    public static bool IsSafe(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 500 || key[0] == '/' || key[^1] == '/') return false;
        foreach (var segment in key.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..") return false;
            if (!segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) return false;
        }
        return true;
    }

    public static bool IsInternal(string key) =>
        key.StartsWith(UploadsFolder + "/", StringComparison.Ordinal) || key.StartsWith(WorkFolder + "/", StringComparison.Ordinal);

    private static string Extension(string extension)
    {
        var clean = (extension ?? "").Trim().ToLowerInvariant();
        if (!clean.StartsWith('.')) clean = "." + clean;
        return clean.Length is >= 2 and <= 10 && clean[1..].All(char.IsAsciiLetterOrDigit) ? clean : ".mp4";
    }

    private static string Clean(string text, bool allowSlash)
    {
        var parts = (text ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => new string(part.ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray()).Trim('-'))
            .Where(part => part.Length > 0 && part != UploadsFolder && part != WorkFolder)
            .ToList();
        return allowSlash ? string.Join('/', parts) : string.Join('-', parts);
    }
}
