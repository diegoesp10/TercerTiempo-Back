using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos.Analysis;

// Lo que se dicen por HTTPS el servicio de vídeo y el trabajador de análisis (TercerTiempo.AnalysisWorker), que corre en
// el equipo con la GPU: el trabajador nunca toca la base ni el disco del servidor, solo /media/analyzer y la descarga
// firmada del vídeo. Entra con su propia clave (Authorization: Analyzer <clave>) y dice qué proceso es en
// X-Analyzer-Instance (equipo:proceso).
public static class AnalyzerProtocol
{
    public const string Scheme = "Analyzer";
    public const string InstanceHeader = "X-Analyzer-Instance";
    public const string NameClaim = "analyzer";
    public const string InstanceClaim = "analyzer_instance";
    public const string Policy = "Analyzer";

    public const int MaxNameLength = 40;
    public const int MaxInstanceLength = 59;
    public const int MaxGoneIds = 200;
    public const int MaxLogLines = 20;
    public const int MaxCrops = MatchVideoAnalysis.MaxAssignments;
    public const int MaxCropBytes = 512 * 1024;
    // El resultado va en una sola petición y el proxy no deja pasar más de 20 MB; en JSON los recortes ocupan 4/3 (base64).
    // El trabajador deja fuera los que no quepan antes de mandarlo.
    public const int MaxCropsTotalBytes = 12 * 1024 * 1024;
    public const int MaxFailureLength = MatchVideoAnalysis.MaxErrorLength;

    // Versiones de acta-propuesta.json que esta app sabe leer. La 2 trae a cada jugador identificado por su dorsal (con el
    // acta oficial) en lugar de cada tracklet suelto.
    public static readonly IReadOnlySet<int> ProposalVersions = new HashSet<int> { 1, 2 };
}

// Quién llama: el nombre de su clave (Analysis:Workers) y su proceso. Con los dos se sabe de quién es cada análisis en
// marcha; dos procesos del mismo trabajador en el mismo equipo comparten el prefijo «nombre@equipo:».
public sealed record AnalyzerCaller(string Name, string Instance)
{
    public string WorkerId => $"{Name}@{Instance}";

    public string MachinePrefix => $"{Name}@{(Instance.Split(':') is [var machine, ..] ? machine : Instance)}:";
}

public sealed record AnalyzerHeartbeatRequest(
    [property: Description("Cuándo arrancó este proceso del trabajador.")]
    DateTimeOffset StartedAt,
    [property: Description("Primer latido del proceso: lo que tuviera a medias otro proceso del mismo trabajador en este equipo se dio por perdido (Start-Analyzer.ps1 no deja dos a la vez) y vuelve a la cola.")]
    bool Fresh = false);

public sealed record AnalyzerHeartbeatResponse(
    [property: Description("Análisis que se han devuelto a la cola (o dado por fallidos) en esta vuelta porque su trabajador dejó de dar señales.")]
    int Recovered);

// Un vídeo para analizar, con todo lo que necesita el analizador (los nombres, el campo y los dorsales del acta oficial)
// y cómo bajar el archivo. Se vuelve a entregar igual (con otro enlace) si el mismo proceso lo pide otra vez.
public sealed record AnalyzerJob(
    Guid AnalysisId,
    Guid VideoId,
    [property: Description("«Local - Visitante (parte)», para el registro.")]
    string Label,
    string OurTeam,
    string RivalTeam,
    decimal? PitchLengthM,
    decimal? PitchWidthM,
    VideoAnalysisRoster? Roster,
    [property: Description("El cuerpo técnico lo ha pausado: se baja el vídeo pero el analizador espera hasta que se reanude.")]
    bool Paused,
    int Attempt,
    AnalyzerVideoFile Video,
    [property: Description("La ejecución de video-analysis en /jobs; el trabajador la devuelve al terminar, fallar o soltarlo.")]
    Guid? JobRunId);

public sealed record AnalyzerVideoFile(
    [property: Description("Nombre del archivo en el almacenamiento del servidor: con todo en el mismo equipo se lee de la carpeta compartida sin bajarlo.")]
    string StorageKey,
    long SizeBytes,
    string ContentType,
    [property: Description("Ruta de la descarga firmada (relativa a la dirección de la app), con rangos para reanudar.")]
    string DownloadPath,
    DateTimeOffset DownloadExpiresAt);

// Lo que cuenta el trabajador mientras analiza (todo opcional; sin nada es solo un latido del análisis).
public sealed record AnalyzerReport(int? Percent = null, VideoAnalysisLive? Live = null, IReadOnlyList<string>? Log = null);

public enum AnalyzerCommand
{
    // Sigue analizando.
    Continue = 1,
    // El cuerpo técnico lo ha pausado: el analizador espera donde va.
    Pause = 2,
    // Ya no es suyo (cancelado, vídeo eliminado, se dio por perdido): para sin devolver nada y lo dice con …/release, que
    // solo cierra su ejecución en «Trabajos».
    Stop = 3,
}

public sealed record AnalyzerReportResponse(AnalyzerCommand Command);

public sealed record AnalyzerResult(
    Guid? JobRunId,
    [property: Description("Dónde dejó el trabajador su carpeta de salida, relativa a la suya (analisis/<vídeo>) o, si escribe junto a los vídeos del servidor en el mismo equipo, a la de los vídeos (analysis/<vídeo>).")]
    string OutputPath,
    string AnalyzerName,
    string AnalyzerVersion,
    IReadOnlyList<VideoAnalysisModel> Models,
    [property: Description("acta-propuesta.json tal cual (versión 1 o 2).")]
    string ProposalJson,
    int Frames,
    decimal BallFramesPct,
    decimal CalibratedFramesPct,
    int AnalyzedSeconds,
    decimal? PitchLengthM,
    decimal? PitchWidthM,
    decimal? ReadFramesPct,
    IReadOnlyList<AnalyzerCrop> Crops);

// El recorte (JPEG) de un jugador de la propuesta; en JSON va en base64.
public sealed record AnalyzerCrop(int Tracklet, byte[] Content);

public sealed record AnalyzerFailure(
    Guid? JobRunId,
    string Message,
    [property: Description("Un fallo del propio análisis (sin GPU, vídeo ilegible, analizador colgado): no se reintenta. Si no, vuelve a la cola mientras queden intentos.")]
    bool Definitive);

public sealed record AnalyzerRelease(Guid? JobRunId);

// false si el análisis ya no era de quien llama (cancelado, eliminado, retomado por otro): no se ha guardado nada.
public sealed record AnalyzerAck(bool Accepted);

public sealed record AnalyzerGoneRequest(IReadOnlyList<Guid> VideoIds);

public sealed record AnalyzerGoneResponse(
    [property: Description("Los vídeos de la lista que ya no existen (borrados): el trabajador borra su copia y su carpeta de salida.")]
    IReadOnlyList<Guid> Gone);
