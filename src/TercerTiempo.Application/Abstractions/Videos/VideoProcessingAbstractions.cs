namespace TercerTiempo.Application.Abstractions.Videos;

// Compresión en segundo plano de los vídeos subidos: H.264 sin bajar de MaxHeight (solo se reduce lo que venga por
// encima), con la calidad fija de Crf, en un proceso aparte de la API (el servicio de vídeo).
public sealed class VideoProcessingOptions
{
    public const string SectionName = "VideoProcessing";

    public bool Enabled { get; set; } = true;

    // Calidad constante de x264: 22 es visualmente igual que el original para fútbol grabado con móvil o cámara.
    public int Crf { get; set; } = 22;

    public string Preset { get; set; } = "medium";

    public int MaxHeight { get; set; } = 1080;

    public int AudioKbps { get; set; } = 128;

    // Un archivo ya en H.264 dentro de un MP4, a MaxHeight o menos y por debajo de este caudal, se deja tal cual.
    public int SkipBelowKbps { get; set; } = 4500;

    // Uno que ya se reproduce en el navegador pero viene más pesado se prueba antes: se comprimen SampleCount trozos de
    // SampleSeconds y, si no ahorran al menos MinSavingPercent, se deja tal cual. Recomprimir lo que ya viene comprimido
    // gasta horas de CPU, apenas lo aligera y pierde calidad. Con SampleCount 0 se comprime siempre.
    public int SampleCount { get; set; } = 3;

    public int SampleSeconds { get; set; } = 20;

    public int MinSavingPercent { get; set; } = 25;

    public int MaxAttempts { get; set; } = 2;

    public int PollSeconds { get; set; } = 30;

    public int TimeoutMinutes { get; set; } = 360;

    public string FfmpegPath { get; set; } = "ffmpeg";

    public string FfprobePath { get; set; } = "ffprobe";
}

public sealed record VideoProbe(
    double DurationSeconds,
    int Width,
    int Height,
    long BitrateBps,
    string? VideoCodec,
    string? AudioCodec,
    string Container);

// MaxHeight null: se conserva la resolución del original.
public sealed record TranscodeProfile(int Crf, string Preset, int? MaxHeight, int AudioKbps);

public sealed record TranscodeResult(long SizeBytes, double DurationSeconds, int Height);

// source es una ruta del disco o un enlace firmado del almacén (ffmpeg lee por rangos solo lo que necesita). La compresión
// entera se hace siempre sobre la copia local: leer dos horas seguidas por la red es lo frágil. Quien lo usa publica el
// resultado (IVideoStorage).
public interface IVideoTranscoder
{
    bool IsAvailable { get; }

    Task<VideoProbe> ProbeAsync(string source, CancellationToken cancellationToken);

    // Caudal (bits por segundo, con el audio) que tendría el vídeo comprimido con profile, midiendo trozos de seconds
    // segundos que empiezan en starts. workFile es donde se escribe cada trozo; se borra al acabar.
    Task<long> SampleBitrateAsync(
        string source, string workFile, TranscodeProfile profile, IReadOnlyList<double> starts, double seconds, CancellationToken cancellationToken);

    // Comprime source en output y comprueba que dura lo mismo. El avance (en %) se comunica esperando a cada aviso, así
    // quien escucha puede guardarlo sin carreras.
    Task<TranscodeResult> TranscodeAsync(
        string source, string output, TranscodeProfile profile, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken);
}

public sealed class VideoTranscodeException(string message) : Exception(message);

// Enlace entre quien sube o borra vídeos y el proceso que los comprime (los dos viven en el servicio de vídeo).
public interface IVideoProcessingSignal
{
    // Hay un vídeo nuevo en la cola.
    void Wake();

    // El vídeo se ha eliminado: si se estaba comprimiendo, se para.
    void Cancel(Guid videoId);

    // Espera a que haya trabajo o a que pase el plazo.
    Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken);

    // Token que se cancela si se pide Cancel(videoId) mientras se comprime ese vídeo.
    IDisposable Track(Guid videoId, out CancellationToken cancellation);
}

// Historial de compresiones y de análisis en /jobs (una ejecución por vídeo), como trabajos video-transcode y
// video-analysis.
public interface IVideoJobLog
{
    Task<Guid?> StartedAsync(string job, string label, CancellationToken cancellationToken);

    Task FinishedAsync(Guid? runId, bool succeeded, string summary, string? error, CancellationToken cancellationToken);
}
