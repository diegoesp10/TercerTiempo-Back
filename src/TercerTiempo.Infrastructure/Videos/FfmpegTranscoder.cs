using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;

namespace TercerTiempo.Infrastructure.Videos;

// ffmpeg y ffprobe como procesos del sistema (en Docker van en la imagen del servicio de vídeo). El avance se lee de
// -progress en la salida estándar; los errores, de la salida de error. La entrada puede ser un enlace firmado del almacén:
// nunca aparece en los errores que se guardan o se registran (daría acceso al archivo mientras no caduca).
internal sealed partial class FfmpegTranscoder(IOptions<VideoProcessingOptions> options, ILogger<FfmpegTranscoder> logger) : IVideoTranscoder
{
    private const int StderrTail = 4000;
    // Microsegundos sin respuesta del almacén tras los que ffmpeg da la lectura por perdida (y la reintenta).
    private const string NetworkTimeoutMicroseconds = "30000000";
    private static readonly TimeSpan DurationTolerance = TimeSpan.FromSeconds(2);

    private bool? _available;

    public bool IsAvailable => _available ??= ToolsRespond();

    public Task<VideoProbe> ProbeAsync(string source, CancellationToken cancellationToken) => ProbeFileAsync(source, cancellationToken);

    public async Task<long> SampleBitrateAsync(
        string source, string workFile, TranscodeProfile profile, IReadOnlyList<double> starts, double seconds, CancellationToken cancellationToken)
    {
        if (starts.Count == 0 || seconds <= 0) throw new ArgumentException("Hace falta al menos un trozo de prueba.", nameof(starts));
        long bytes = 0;
        try
        {
            foreach (var start in starts)
            {
                await RunFfmpegAsync(Arguments(source, workFile, profile, start, seconds), seconds, static (_, _) => Task.CompletedTask, cancellationToken);
                bytes += new FileInfo(workFile).Length;
                TryDelete(workFile);
            }
        }
        finally
        {
            TryDelete(workFile);
        }
        return (long)(bytes * 8 / (seconds * starts.Count));
    }

    public async Task<TranscodeResult> TranscodeAsync(
        string source, string output, TranscodeProfile profile, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken)
    {
        var input = await ProbeFileAsync(source, cancellationToken);

        try
        {
            await RunFfmpegAsync(Arguments(source, output, profile), input.DurationSeconds, progress, cancellationToken);

            var result = await ProbeFileAsync(output, cancellationToken);
            if (Math.Abs(result.DurationSeconds - input.DurationSeconds) > DurationTolerance.TotalSeconds)
                throw new VideoTranscodeException($"El comprimido dura {Describe(result.DurationSeconds)} y el original {Describe(input.DurationSeconds)}: no se da por bueno.");

            return new TranscodeResult(new FileInfo(output).Length, result.DurationSeconds, result.Height);
        }
        catch
        {
            TryDelete(output);
            throw;
        }
    }

    // Vídeo H.264 (perfil high, yuv420p: lo reproduce cualquier navegador y móvil), un fotograma clave cada 120 para
    // saltar fino en la línea de tiempo, audio AAC estéreo y el índice al principio (faststart) para empezar a verlo
    // sin descargarlo entero. Solo el primer vídeo y el primer audio: las pistas de datos de las cámaras no caben en MP4.
    // Con start y seconds, solo ese trozo (para la prueba): se salta hasta start sin leer lo anterior.
    internal static IReadOnlyList<string> Arguments(string source, string output, TranscodeProfile profile, double? start = null, double? seconds = null)
    {
        var args = new List<string> { "-y", "-nostdin", "-hide_banner", "-loglevel", "error", "-nostats", "-progress", "pipe:1" };
        args.AddRange(NetworkInput(source));
        if (start is { } from) args.AddRange(["-ss", from.ToString("0.###", CultureInfo.InvariantCulture)]);
        args.AddRange(["-i", source]);
        if (seconds is { } length) args.AddRange(["-t", length.ToString("0.###", CultureInfo.InvariantCulture)]);
        args.AddRange(["-map", "0:v:0", "-map", "0:a:0?", "-sn", "-dn"]);
        if (profile.MaxHeight is { } height) args.AddRange(["-vf", $"scale=-2:{height}"]);
        args.AddRange(
        [
            "-c:v", "libx264", "-preset", profile.Preset, "-crf", profile.Crf.ToString(CultureInfo.InvariantCulture),
            "-profile:v", "high", "-pix_fmt", "yuv420p", "-g", "120",
            "-c:a", "aac", "-b:a", $"{profile.AudioKbps}k", "-ac", "2",
            "-movflags", "+faststart", "-f", "mp4", output,
        ]);
        return args;
    }

    // Lo que imprime -progress: out_time_us (microsegundos) en las versiones nuevas, out_time_ms en las anteriores
    // (también microsegundos, pese al nombre). null si la línea no dice por dónde va.
    internal static double? ProgressSeconds(string line)
    {
        var separator = line.IndexOf('=');
        if (separator <= 0) return null;
        var key = line.AsSpan(0, separator).Trim();
        if (!key.SequenceEqual("out_time_us") && !key.SequenceEqual("out_time_ms")) return null;
        return long.TryParse(line.AsSpan(separator + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var micro) && micro >= 0
            ? micro / 1_000_000d
            : null;
    }

    internal static VideoProbe ParseProbe(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        string? videoCodec = null, audioCodec = null;
        int width = 0, height = 0;
        double streamDuration = 0;
        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                var type = Text(stream, "codec_type");
                if (type == "video" && videoCodec is null)
                {
                    videoCodec = Text(stream, "codec_name");
                    width = Number(stream, "width");
                    height = Number(stream, "height");
                    streamDuration = Decimal(stream, "duration");
                }
                else if (type == "audio" && audioCodec is null)
                {
                    audioCodec = Text(stream, "codec_name");
                }
            }
        }

        var format = root.TryGetProperty("format", out var f) ? f : default;
        var duration = format.ValueKind == JsonValueKind.Object ? Decimal(format, "duration") : 0;
        if (duration <= 0) duration = streamDuration;
        var bitrate = format.ValueKind == JsonValueKind.Object ? (long)Decimal(format, "bit_rate") : 0;
        var size = format.ValueKind == JsonValueKind.Object ? (long)Decimal(format, "size") : 0;
        if (bitrate <= 0 && duration > 0 && size > 0) bitrate = (long)(size * 8 / duration);
        var container = format.ValueKind == JsonValueKind.Object ? Text(format, "format_name") ?? "" : "";

        if (videoCodec is null || duration <= 0 || height <= 0)
            throw new VideoTranscodeException("ffprobe no reconoce el archivo como un vídeo.");

        return new VideoProbe(duration, width, height, bitrate, videoCodec, audioCodec, container);
    }

    // Leyendo del almacén: se corta si deja de responder y ffmpeg vuelve a pedir desde donde iba si se cae la conexión.
    internal static IReadOnlyList<string> NetworkInput(string source) => IsLink(source)
        ? ["-rw_timeout", NetworkTimeoutMicroseconds, "-reconnect", "1", "-reconnect_on_network_error", "1", "-reconnect_delay_max", "10"]
        : [];

    private static bool IsLink(string source) =>
        source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    private async Task<VideoProbe> ProbeFileAsync(string source, CancellationToken cancellationToken)
    {
        string[] network = IsLink(source) ? ["-rw_timeout", NetworkTimeoutMicroseconds] : [];
        var (exitCode, stdout, stderr) = await RunAsync(options.Value.FfprobePath,
            ["-v", "error", .. network, "-print_format", "json", "-show_format", "-show_streams", source], TimeSpan.FromMinutes(2), cancellationToken);
        if (exitCode != 0)
            throw new VideoTranscodeException($"ffprobe devolvió {exitCode}: {Trim(stderr)}");
        return ParseProbe(stdout);
    }

    private async Task RunFfmpegAsync(IReadOnlyList<string> arguments, double durationSeconds, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(Math.Max(1, options.Value.TimeoutMinutes)));

        using var process = Start(options.Value.FfmpegPath, arguments);
        var stderr = new StringBuilder();
        var errors = CollectAsync(process.StandardError, stderr);
        var lastPercent = -1;

        try
        {
            while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
            {
                if (ProgressSeconds(line) is not { } seconds || durationSeconds <= 0) continue;
                var percent = Math.Clamp((int)Math.Floor(seconds / durationSeconds * 100), 0, 99);
                if (percent == lastPercent) continue;
                lastPercent = percent;
                await progress(percent, cancellationToken);
            }

            await process.WaitForExitAsync(timeout.Token);
        }
        catch
        {
            Kill(process);
            if (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
                throw new VideoTranscodeException($"ffmpeg superó el tiempo máximo de {options.Value.TimeoutMinutes} minutos.");
            throw;
        }
        finally
        {
            await errors;
        }

        // Si ffmpeg muere porque el servicio se está parando (lo matan con él), no es un fallo del vídeo: vuelve a la cola.
        cancellationToken.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new VideoTranscodeException($"ffmpeg devolvió {process.ExitCode}: {Trim(stderr.ToString())}");
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        using var process = Start(fileName, arguments);
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var reads = Task.WhenAll(CollectAsync(process.StandardOutput, stdout, int.MaxValue), CollectAsync(process.StandardError, stderr));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch
        {
            Kill(process);
            throw;
        }
        await reads;
        return (process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static Process Start(string fileName, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new VideoTranscodeException($"No se pudo arrancar {fileName}.");
    }

    private static async Task CollectAsync(StreamReader reader, StringBuilder into, int keep = StderrTail)
    {
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            into.Append(buffer, 0, read);
            if (into.Length > keep) into.Remove(0, into.Length - keep);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Ya había terminado.
        }
    }

    private bool ToolsRespond()
    {
        foreach (var tool in new[] { options.Value.FfmpegPath, options.Value.FfprobePath })
        {
            try
            {
                using var process = Start(tool, ["-version"]);
                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                if (!process.WaitForExit(TimeSpan.FromSeconds(15)) || process.ExitCode != 0)
                {
                    logger.LogWarning("{Tool} no responde: los vídeos se quedarán sin comprimir", tool);
                    return false;
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or VideoTranscodeException or InvalidOperationException)
            {
                logger.LogWarning("{Tool} no está instalado o no se encuentra ({Error}): los vídeos se quedarán sin comprimir", tool, ex.Message);
                return false;
            }
        }
        return true;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // Lo limpia el servicio al arrancar.
        }
    }

    internal static string Trim(string text)
    {
        var compact = Link().Replace(text.ReplaceLineEndings(" ").Trim(), "(enlace del almacén)");
        return compact.Length > 500 ? compact[^500..] : compact;
    }

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Link();

    private static string Describe(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture);

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;

    // ffprobe escribe los números como texto ("5781.700000").
    private static double Decimal(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0,
        };
    }
}
