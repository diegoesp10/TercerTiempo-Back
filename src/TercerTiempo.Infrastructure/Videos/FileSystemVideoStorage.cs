using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;

namespace TercerTiempo.Infrastructure.Videos;

// Los vídeos en el disco del servidor (Videos:Directory): cada clave es una ruta relativa a esa carpeta. Junto a los vídeos
// están uploads/ (subidas a medias), processing/ (compresiones en marcha) y analysis/ (lo que deja el analizador).
internal sealed class FileSystemVideoStorage(IOptions<VideoOptions> options) : IVideoStorage
{
    private const string AnalysisFolder = "analysis";

    private string Root => Path.GetFullPath(options.Value.Directory);

    public VideoStorageInfo Info => new(VideoStorageOptions.DiskProvider, Root, DirectLinks: false);

    public async Task<string> SaveAsync(Stream content, long length, VideoObjectName name, string contentType, CancellationToken cancellationToken)
    {
        var key = VideoKeys.New(name);
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            await content.CopyToAsync(file, cancellationToken);
        }
        catch
        {
            TryDelete(path);
            throw;
        }
        return key;
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        var path = Resolve(storageKey);
        if (!File.Exists(path))
            throw new FileNotFoundException("El archivo del vídeo no está en el almacenamiento.", storageKey);

        // FileShare.Delete: en Windows, que alguien esté viendo el original no impide borrarlo al acabar la compresión.
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 16, useAsync: true);
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        var path = Resolve(storageKey);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    // Subida por trozos: un temporal en uploads/ que se mueve a su sitio al completarse. La clave de la subida es
    // «clave final|temporal».
    public Task<string> BeginUploadAsync(VideoObjectName name, string contentType, CancellationToken cancellationToken)
    {
        var key = VideoKeys.New(name);
        var temp = Guid.CreateVersion7().ToString("N");
        Directory.CreateDirectory(Path.Combine(Root, VideoKeys.UploadsFolder));
        using (File.Create(TempPath(temp))) { }
        return Task.FromResult($"{key}|{temp}");
    }

    // Cada trozo se escribe a partir de los bytes ya confirmados: si una petición anterior se cortó a medias, lo que
    // dejó escrito se descarta antes, y si esta se corta, también. Así el reintento del mismo trozo nunca corrompe el archivo.
    public async Task<long> AppendUploadAsync(string uploadKey, int chunkIndex, Stream chunk, long offset, long length, CancellationToken cancellationToken)
    {
        var path = UploadOf(uploadKey).Temp;
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        file.SetLength(offset);
        file.Seek(0, SeekOrigin.End);
        try
        {
            await chunk.CopyToAsync(file, cancellationToken);
        }
        catch
        {
            file.SetLength(offset);
            throw;
        }

        var written = file.Length - offset;
        if (written != length)
        {
            file.SetLength(offset);
            return 0;
        }

        return written;
    }

    public Task<string> CommitUploadAsync(string uploadKey, long expectedBytes, CancellationToken cancellationToken)
    {
        var (key, temp) = UploadOf(uploadKey);
        var size = new FileInfo(temp).Length;
        if (size != expectedBytes)
            throw new InvalidOperationException($"La subida mide {size} bytes y se esperaban {expectedBytes}.");

        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Move(temp, path);
        return Task.FromResult(key);
    }

    public Task DiscardUploadAsync(string uploadKey, CancellationToken cancellationToken)
    {
        TryDelete(UploadOf(uploadKey).Temp);
        return Task.CompletedTask;
    }

    public Task<long?> AvailableBytesAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Root);
        try
        {
            return Task.FromResult<long?>(new DriveInfo(Root).AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Task.FromResult<long?>(null);
        }
    }

    public Task<Uri?> DirectLinkAsync(string storageKey, VideoLink link, CancellationToken cancellationToken) => Task.FromResult<Uri?>(null);

    public Task<VideoLocalCopy> LocalCopyAsync(string storageKey, CancellationToken cancellationToken)
    {
        var path = Resolve(storageKey);
        if (!File.Exists(path))
            throw new FileNotFoundException("El archivo del vídeo no está en el almacenamiento.", storageKey);
        return Task.FromResult(new VideoLocalCopy(path));
    }

    public string NewWorkFile(string extension) => VideoWorkFolder.NewFile(Root, extension);

    public Task<string> PublishAsync(string workFile, VideoObjectName name, string contentType, CancellationToken cancellationToken)
    {
        var key = VideoKeys.New(name);
        var path = Resolve(key);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Move(workFile, path);
        }
        catch
        {
            TryDelete(workFile);
            throw;
        }
        return Task.FromResult(key);
    }

    public int CleanWork() => VideoWorkFolder.Clean(Root);

    public async IAsyncEnumerable<StoredVideoObject> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var root = Root;
        if (!Directory.Exists(root)) yield break;

        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            if (VideoKeys.IsInternal(key) || key.StartsWith(AnalysisFolder + "/", StringComparison.Ordinal)) continue;

            var info = new FileInfo(path);
            yield return new StoredVideoObject(key, info.Length, info.LastWriteTimeUtc);
        }
        await Task.CompletedTask;
    }

    private string TempPath(string temp) => Path.Combine(Root, VideoKeys.UploadsFolder, $"{temp}.part");

    // Las subidas empezadas antes de las carpetas guardaban solo «uploads/<id>.part»: el vídeo se queda con ese id.
    private (string Key, string Temp) UploadOf(string uploadKey)
    {
        var separator = uploadKey.IndexOf('|');
        if (separator < 0)
        {
            var legacy = Path.GetFileNameWithoutExtension(uploadKey);
            if (!VideoKeys.IsSafe(legacy)) throw new InvalidOperationException("Clave de subida no válida.");
            return ($"{legacy}.mp4", TempPath(legacy));
        }

        var key = uploadKey[..separator];
        var temp = uploadKey[(separator + 1)..];
        if (!VideoKeys.IsSafe(key) || temp.Length == 0 || !temp.All(char.IsAsciiLetterOrDigit))
            throw new InvalidOperationException("Clave de subida no válida.");
        return (key, TempPath(temp));
    }

    private string Resolve(string storageKey)
    {
        if (!VideoKeys.IsSafe(storageKey))
            throw new InvalidOperationException("Clave de almacenamiento no válida.");

        var root = Root;
        var path = Path.GetFullPath(Path.Combine(root, storageKey.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Clave de almacenamiento no válida.");
        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

// La carpeta de trabajo de la compresión (processing/ junto a los vídeos, en el volumen y no en /tmp, que en Docker va en
// memoria): ffmpeg escribe ahí y, con R2, también se baja ahí el original.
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
