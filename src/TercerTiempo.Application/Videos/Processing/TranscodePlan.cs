using TercerTiempo.Application.Abstractions.Videos;

namespace TercerTiempo.Application.Videos.Processing;

public abstract record TranscodeDecision
{
    public sealed record Keep(string Reason) : TranscodeDecision;

    public sealed record Transcode(TranscodeProfile Profile) : TranscodeDecision;

    // Ya se reproduce en el navegador pero viene pesado: antes de comprimirlo entero se prueba con unos trozos.
    public sealed record Sample(TranscodeProfile Profile) : TranscodeDecision;
}

// Qué hacer con un vídeo recién subido: dejarlo como está si ya viene ligero y en un formato que el navegador reproduce,
// convertirlo si no lo reproduce o es más grande que MaxHeight (y entonces se reduce), y en lo demás probar primero si
// comprimirlo lo aligera de verdad. Un vídeo que ya se comprimió una vez (de la cámara, de un editor o de aquí) apenas baja
// y pierde calidad cada vez.
public static class TranscodePlan
{
    // Se reproduce en cualquier navegador tal cual (H.264 y AAC en MP4) y no pasa de MaxHeight.
    public static bool Playable(VideoProbe probe, VideoProcessingOptions options)
    {
        var h264 = string.Equals(probe.VideoCodec, "h264", StringComparison.OrdinalIgnoreCase);
        var mp4 = probe.Container.Split(',').Any(c => c.Trim().Equals("mp4", StringComparison.OrdinalIgnoreCase));
        var aac = probe.AudioCodec is null || string.Equals(probe.AudioCodec, "aac", StringComparison.OrdinalIgnoreCase);
        return probe.Height <= options.MaxHeight && h264 && mp4 && aac;
    }

    public static TranscodeDecision Decide(VideoProbe probe, VideoProcessingOptions options)
    {
        var tooTall = probe.Height > options.MaxHeight;
        var light = probe.BitrateBps > 0 && probe.BitrateBps <= options.SkipBelowKbps * 1000L;
        var playable = Playable(probe, options);

        if (playable && light)
            return new TranscodeDecision.Keep($"ya viene en H.264 a {probe.BitrateBps / 1000} kbps");

        var profile = new TranscodeProfile(options.Crf, options.Preset, tooTall ? options.MaxHeight : null, options.AudioKbps);
        // Uno corto se comprime sin probar: tarda poco más que la prueba.
        var worthSampling = options.SampleCount > 0 && options.SampleSeconds > 0
            && probe.DurationSeconds >= options.SampleCount * options.SampleSeconds * 3d;
        return playable && worthSampling ? new TranscodeDecision.Sample(profile) : new TranscodeDecision.Transcode(profile);
    }

    // Trozos repartidos por el vídeo (sin el principio ni el final, que suelen ser la grada o el vestuario).
    public static IReadOnlyList<double> SampleStarts(double durationSeconds, VideoProcessingOptions options) =>
        Enumerable.Range(1, options.SampleCount)
            .Select(i => Math.Max(0, durationSeconds * i / (options.SampleCount + 1) - options.SampleSeconds / 2d))
            .ToList();

    // Lo que ahorraría comprimirlo, en %, con el caudal de los trozos de prueba frente al del original.
    public static int SavingPercent(VideoProbe probe, long sampledBps) =>
        probe.BitrateBps > 0 && sampledBps > 0 ? (int)Math.Round((1 - (double)sampledBps / probe.BitrateBps) * 100) : 100;

    public static TranscodeDecision AfterSample(VideoProbe probe, long sampledBps, TranscodeProfile profile, VideoProcessingOptions options)
    {
        var saving = SavingPercent(probe, sampledBps);
        if (saving >= options.MinSavingPercent) return new TranscodeDecision.Transcode(profile);
        return new TranscodeDecision.Keep(saving <= 0
            ? "comprimirlo no lo haría más ligero"
            : $"comprimirlo solo ahorraría un {saving} %");
    }
}
