using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Infrastructure.Videos;

namespace TercerTiempo.Application.Tests;

// Compresión real con el ffmpeg instalado en la máquina (en la imagen del servicio de vídeo siempre lo está):
// TT_RUN_FFMPEG_TESTS=1. Sin la variable no hace nada.
public class FfmpegIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tt-ffmpeg-" + Guid.NewGuid().ToString("N"));

    private static bool Enabled => Environment.GetEnvironmentVariable("TT_RUN_FFMPEG_TESTS") == "1";

    [Fact]
    public async Task Compresses_a_clip_and_keeps_its_duration()
    {
        if (!Enabled) return;

        var transcoder = Build();
        Assert.True(transcoder.IsAvailable);
        var source = await GenerateClipAsync(seconds: 3, height: 720);

        var probe = await transcoder.ProbeAsync(source, default);
        Assert.Equal("h264", probe.VideoCodec);
        Assert.Equal(720, probe.Height);
        Assert.InRange(probe.DurationSeconds, 2.5, 3.5);

        var output = Path.Combine(_root, "salida.mp4");
        var reported = new List<int>();
        var result = await transcoder.TranscodeAsync(source, output, new TranscodeProfile(28, "ultrafast", 360, 64), (percent, _) =>
        {
            reported.Add(percent);
            return Task.CompletedTask;
        }, default);

        Assert.Equal(360, result.Height);
        Assert.InRange(result.DurationSeconds, 2.5, 3.5);
        Assert.True(File.Exists(output));
        Assert.Equal(new FileInfo(output).Length, result.SizeBytes);
        Assert.All(reported, p => Assert.InRange(p, 0, 99));
    }

    // Lo ya comprimido apenas baja al recomprimirlo; lo grabado con mucha calidad, sí. La prueba por trozos lo distingue.
    [Fact]
    public async Task Samples_tell_a_heavy_recording_from_one_already_compressed()
    {
        if (!Enabled) return;

        var transcoder = Build();
        var heavy = await GenerateClipAsync(seconds: 12, height: 720, crf: 0);
        var profile = new TranscodeProfile(22, "veryfast", null, 64);
        var work = Path.Combine(_root, "muestra.mp4");

        var heavyProbe = await transcoder.ProbeAsync(heavy, default);
        var heavySample = await transcoder.SampleBitrateAsync(heavy, work, profile, [2, 7], 3, default);
        Assert.True(heavySample < heavyProbe.BitrateBps / 2, $"{heavySample} frente a {heavyProbe.BitrateBps}");
        Assert.False(File.Exists(work));

        var compressed = Path.Combine(_root, "comprimido.mp4");
        await transcoder.TranscodeAsync(heavy, compressed, profile, (_, _) => Task.CompletedTask, default);
        var compressedProbe = await transcoder.ProbeAsync(compressed, default);
        var again = await transcoder.SampleBitrateAsync(compressed, work, profile, [2, 7], 3, default);
        Assert.True(again > compressedProbe.BitrateBps * 0.6, $"{again} frente a {compressedProbe.BitrateBps}");
    }

    [Fact]
    public async Task Cancelled_compression_leaves_no_output_behind()
    {
        if (!Enabled) return;

        var transcoder = Build();
        var source = await GenerateClipAsync(seconds: 20, height: 720);
        var output = Path.Combine(_root, "salida.mp4");

        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transcoder.TranscodeAsync(source, output, new TranscodeProfile(28, "veryslow", null, 64), (_, _) =>
        {
            cancellation.Cancel();
            return Task.CompletedTask;
        }, cancellation.Token));

        Assert.False(File.Exists(output));
    }

    private FfmpegTranscoder Build()
    {
        Directory.CreateDirectory(_root);
        return new FfmpegTranscoder(Options.Create(new VideoProcessingOptions()), NullLogger<FfmpegTranscoder>.Instance);
    }

    // Un clip sintético (barras de prueba y un tono) codificado deprisa: lo que subiría una cámara, en pequeño.
    private async Task<string> GenerateClipAsync(int seconds, int height, int crf = 18)
    {
        var path = Path.Combine(_root, $"clip-{Guid.NewGuid():N}.mp4");
        var info = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[]
                 {
                     "-y", "-nostdin", "-loglevel", "error",
                     "-f", "lavfi", "-i", $"testsrc=duration={seconds}:size={height * 16 / 9}x{height}:rate=25",
                     "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds}",
                     "-c:v", "libx264", "-preset", "ultrafast", "-crf", crf.ToString(System.Globalization.CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest",
                     path,
                 })
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var errors = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, errors);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
