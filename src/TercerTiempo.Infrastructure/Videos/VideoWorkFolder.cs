namespace TercerTiempo.Infrastructure.Videos;

// La carpeta de trabajo de la compresión (processing/ dentro de Videos:Directory, en el volumen del servicio de vídeo y no
// en /tmp, que en Docker va en memoria): el original que se baja de R2 y lo que escribe ffmpeg antes de subirlo. Es lo
// único de los vídeos que pasa por el disco del servidor, y se vacía al terminar cada vídeo y al arrancar.
internal static class VideoWorkFolder
{
    public static string NewFile(string root, string extension)
    {
        var folder = Path.Combine(root, VideoKeys.WorkFolder);
        Directory.CreateDirectory(folder);
        var clean = extension.StartsWith('.') && extension.Length <= 10 && extension[1..].All(char.IsAsciiLetterOrDigit) ? extension.ToLowerInvariant() : ".bin";
        return Path.Combine(folder, $"{Guid.CreateVersion7():N}{clean}");
    }

    public static int Clean(string root)
    {
        var folder = Path.Combine(root, VideoKeys.WorkFolder);
        if (!Directory.Exists(folder)) return 0;
        var files = Directory.GetFiles(folder);
        foreach (var file in files) File.Delete(file);
        return files.Length;
    }
}
