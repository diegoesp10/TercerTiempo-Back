using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos.Analysis;

namespace TercerTiempo.Infrastructure.Videos.AnalysisWorker;

// El archivo que analiza el analizador y la carpeta donde deja lo suyo. OutputKey es cómo se apunta esa carpeta en el
// servidor (no la usa nadie para leer: el resultado viaja en la petición).
internal sealed record AnalyzerFiles(string VideoPath, string OutputFolder, string OutputKey, bool Shared);

// Dónde están el vídeo y lo que deja el analizador en el equipo del trabajador. Con todo en el mismo equipo
// (SharedVideosDirectory: el volumen de los vídeos del servidor) el vídeo se lee de ahí sin bajarlo y la salida queda junto
// a los vídeos (analysis\<vídeo>), como antes. Si no, el vídeo se baja a WorkDirectory\descargas\<vídeo> y la salida va a
// WorkDirectory\analisis\<vídeo>; las dos se quedan hasta que el club borra el vídeo en la app (CleanUpAsync lo pregunta).
internal sealed class AnalyzerLocalCopies(IOptions<AnalysisWorkerOptions> options, IAnalyzerApi api, AnalysisWorkerTimings timings, TimeProvider clock, ILogger<AnalyzerLocalCopies> logger)
{
    internal const string DownloadsFolder = "descargas";
    internal const string OutputsFolder = "analisis";

    // Lo que se deja libre en el disco además del vídeo (el analizador también escribe lo suyo).
    private const long DiskMargin = 1L << 30;

    public string WorkDirectory => Path.GetFullPath(Environment.ExpandEnvironmentVariables(options.Value.WorkDirectory));

    public string DownloadFolder(Guid videoId) => Path.Combine(WorkDirectory, DownloadsFolder, videoId.ToString("N"));

    public string OutputFolder(Guid videoId) => Path.Combine(WorkDirectory, OutputsFolder, videoId.ToString("N"));

    // El vídeo en el volumen compartido, si está configurado y el archivo está ahí; si no, null (se baja por HTTPS).
    public AnalyzerFiles? Shared(AnalyzerJob job)
    {
        var configured = options.Value.SharedVideosDirectory;
        if (string.IsNullOrWhiteSpace(configured)) return null;

        var root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(configured));
        var video = Inside(root, job.Video.StorageKey);
        if (video is null || !File.Exists(video))
        {
            logger.LogWarning("Vídeo {Video}: no está en la carpeta compartida ({Folder}); se baja por la API", job.VideoId, root);
            return null;
        }

        var key = UvVideoAnalyzer.OutputKey(job.VideoId);
        return new AnalyzerFiles(video, Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)), key, Shared: true);
    }

    // Baja el vídeo (o sigue con lo que hubiera bajado) y devuelve dónde queda. Si ya estaba entero (se vuelve a analizar),
    // no lo baja otra vez. Los fallos pasajeros (la red, un corte del servidor) se reintentan, siguiendo donde se quedó.
    public async Task<AnalyzerFiles> DownloadAsync(AnalyzerJob job, JobReporter reporter, CancellationToken cancellationToken)
    {
        var folder = DownloadFolder(job.VideoId);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, FileName(job.Video.StorageKey));
        var part = target + ".part";
        var output = new AnalyzerFiles(target, OutputFolder(job.VideoId), $"{OutputsFolder}/{job.VideoId:N}", Shared: false);

        // Lo de un archivo anterior del mismo vídeo (otra clave en el almacenamiento) ya no sirve.
        foreach (var file in Directory.EnumerateFiles(folder))
            if (!string.Equals(file, target, StringComparison.OrdinalIgnoreCase) && !string.Equals(file, part, StringComparison.OrdinalIgnoreCase))
                TryDelete(file);

        if (File.Exists(target) && new FileInfo(target).Length == job.Video.SizeBytes)
        {
            logger.LogInformation("Vídeo {Video}: ya estaba bajado en este equipo", job.VideoId);
            return output;
        }
        if (File.Exists(target)) TryDelete(target);

        var already = File.Exists(part) ? new FileInfo(part).Length : 0;
        EnsureSpace(folder, job.Video.SizeBytes - already);

        reporter.Log(string.Create(CultureInfo.GetCultureInfo("es-ES"), $"Bajando el vídeo al equipo del analizador ({Size(job.Video.SizeBytes)})."));
        var started = clock.GetUtcNow();
        var lastLog = started;
        var lastPercent = -1;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var total = await api.DownloadAsync(job, part, written =>
                {
                    var percent = job.Video.SizeBytes > 0 ? (int)(written * 100 / job.Video.SizeBytes) : 0;
                    var now = clock.GetUtcNow();
                    if (percent / 10 == lastPercent / 10 && now - lastLog < TimeSpan.FromMinutes(1)) return;
                    lastPercent = percent;
                    lastLog = now;
                    logger.LogInformation("Vídeo {Video}: bajado el {Percent} % ({Written} de {Total})", job.VideoId, percent, Size(written), Size(job.Video.SizeBytes));
                }, cancellationToken);
                if (job.Video.SizeBytes > 0 && total != job.Video.SizeBytes)
                    throw new IOException($"El vídeo bajado ocupa {total} bytes y en el servidor {job.Video.SizeBytes}.");
                break;
            }
            catch (AnalyzerServerException ex) when (ex.Transient && attempt + 1 < timings.DownloadAttempts)
            {
                var wait = timings.Backoff(attempt);
                logger.LogWarning("Vídeo {Video}: {Reason}; se sigue en {Seconds:0} s desde donde iba", job.VideoId, ex.Message, wait.TotalSeconds);
                await Task.Delay(wait, clock, cancellationToken);
            }
        }

        File.Move(part, target, overwrite: true);
        var minutes = (int)Math.Round((clock.GetUtcNow() - started).TotalMinutes);
        reporter.Log(minutes < 1 ? "Vídeo bajado en menos de un minuto." : string.Create(CultureInfo.GetCultureInfo("es-ES"), $"Vídeo bajado en {minutes} min."));
        return output;
    }

    // Pregunta al servidor cuáles de los vídeos que tiene este equipo (bajados o con salida del analizador) ya no existen y
    // borra lo suyo. Solo toca carpetas con el nombre de un vídeo y solo si el servidor dice que se ha borrado.
    public async Task CleanUpAsync(CancellationToken cancellationToken)
    {
        var folders = new Dictionary<Guid, List<string>>();
        foreach (var parent in new[] { DownloadsFolder, OutputsFolder })
        {
            var path = Path.Combine(WorkDirectory, parent);
            if (!Directory.Exists(path)) continue;
            foreach (var folder in Directory.EnumerateDirectories(path))
                if (Guid.TryParseExact(Path.GetFileName(folder), "N", out var videoId))
                    (folders.TryGetValue(videoId, out var list) ? list : folders[videoId] = []).Add(folder);
        }
        if (folders.Count == 0) return;

        var removed = 0;
        foreach (var batch in folders.Keys.Chunk(AnalyzerProtocol.MaxGoneIds))
        {
            foreach (var videoId in await api.GoneAsync(batch, cancellationToken))
            {
                if (!folders.TryGetValue(videoId, out var paths)) continue;
                foreach (var folder in paths)
                {
                    try
                    {
                        Directory.Delete(folder, recursive: true);
                        removed++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        logger.LogWarning("No se pudo borrar {Folder} (de un vídeo que ya no existe): {Reason}", folder, ex.Message);
                    }
                }
            }
        }
        if (removed > 0) logger.LogInformation("Borradas {Count} carpetas de vídeos que el club ya ha eliminado", removed);
    }

    private void EnsureSpace(string folder, long needed)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(folder) ?? folder);
            if (drive.AvailableFreeSpace < needed + DiskMargin)
                throw new IOException(string.Create(CultureInfo.GetCultureInfo("es-ES"),
                    $"No queda espacio en el equipo del analizador para bajar el vídeo: hacen falta {Size(needed + DiskMargin)} y quedan {Size(drive.AvailableFreeSpace)}."));
        }
        catch (ArgumentException)
        {
            // Una ruta de red u otra unidad que DriveInfo no sabe medir: se intenta igualmente.
        }
    }

    // La ruta dentro de la carpeta compartida, nunca fuera de ella (la clave viene del servidor, pero no se da por buena).
    private static string? Inside(string root, string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey)) return null;
        var path = Path.GetFullPath(Path.Combine(root, storageKey.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    private static string FileName(string storageKey)
    {
        var name = Path.GetFileName(storageKey.Replace('\\', '/').Split('/').LastOrDefault() ?? "");
        return name.Length is > 0 and <= 120 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.StartsWith('.') ? name : "video.mp4";
    }

    private void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("No se pudo borrar {File}: {Reason}", file, ex.Message);
        }
    }

    private static string Size(long bytes) => bytes >= 1L << 30
        ? string.Create(CultureInfo.GetCultureInfo("es-ES"), $"{bytes / (double)(1L << 30):0.0} GB")
        : string.Create(CultureInfo.GetCultureInfo("es-ES"), $"{Math.Max(1, bytes / (1 << 20))} MB");
}
