using System.ComponentModel;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Abstractions.Videos;

// Análisis del vídeo de un partido con TercerTiempo.Analisis (Python + GPU). El servidor no tiene GPU: cuando un vídeo
// termina de comprimirse entra en la cola, y lo analiza el trabajador de análisis (TercerTiempo.AnalysisWorker) desde el
// equipo que tenga la GPU, hablando solo con /media/analyzer por HTTPS. Estas son las opciones del servidor.
public sealed class VideoAnalysisOptions
{
    public const string SectionName = "Analysis";

    // Se admiten análisis: la API deja pedirlos y el compresor encola cada vídeo al terminar. Desactivado donde nadie va a
    // conectar un trabajador (los vídeos no entran en la cola y la app lo dice).
    public bool Enabled { get; set; }

    // Intentos por vídeo ante fallos pasajeros (la red, el disco) o un trabajador que murió a medias; un fallo del propio
    // análisis (sin GPU, vídeo ilegible) no se reintenta.
    public int MaxAttempts { get; set; } = 2;

    // Un análisis «en marcha» cuyo trabajador lleva más de esto sin dar señales vuelve a la cola.
    public int LeaseMinutes { get; set; } = 10;

    // Lo que dura el enlace firmado con el que el trabajador baja el archivo del vídeo (y solo mientras tenga el análisis).
    public int DownloadLinkMinutes { get; set; } = 360;

    // Los trabajadores que pueden entrar: cada uno con su nombre y la huella SHA-256 (hexadecimal) de su clave; la clave
    // nunca se guarda en el servidor. La genera New-AnalyzerKey.ps1.
    public List<VideoAnalysisWorkerKey> Workers { get; set; } = [];
}

public sealed class VideoAnalysisWorkerKey
{
    public string Name { get; set; } = "";

    public string KeyHash { get; set; } = "";
}

// Opciones del trabajador de análisis (TercerTiempo.AnalysisWorker): el proceso que corre en el equipo con la GPU, pide
// trabajo al servidor, baja el vídeo, lanza el analizador y devuelve lo que deja.
public sealed class AnalysisWorkerOptions
{
    public const string SectionName = "AnalysisWorker";

    // Dirección de la app (la misma de la web; en local, http://127.0.0.1:8180): de ella cuelgan /media/analyzer y la
    // descarga del vídeo.
    public string Server { get; set; } = "";

    // La clave de este trabajador (su huella va en Analysis:Workers del servidor). Fuera de los entornos locales nunca va en
    // un archivo del repositorio: Start-Analyzer.ps1 la guarda cifrada con DPAPI y se la pasa al arrancar.
    public string Key { get; set; } = "";

    // Ejecutable de uv; admite variables de entorno (%APPDATA%\Python\Python314\Scripts\uv.exe).
    public string UvPath { get; set; } = "uv";

    // Carpeta del analizador (la de su pyproject.toml): desde ella se lanza «uv run tt-analisis analizar».
    public string Directory { get; set; } = "";

    // Carpeta propia del trabajador: los vídeos bajados (descargas\) y lo que deja el analizador (analisis\), hasta que el
    // club borre el vídeo en la app. Admite variables de entorno.
    public string WorkDirectory { get; set; } = @"%LOCALAPPDATA%\TercerTiempo\analizador";

    // Solo con todo en el mismo equipo (FakeDatos, Development): la carpeta de los vídeos del servidor (el volumen de
    // Docker). El vídeo se lee de ahí sin bajarlo y la salida queda en su analysis\, como antes. Vacía = siempre por HTTPS.
    public string SharedVideosDirectory { get; set; } = "";

    // Solo un tramo del vídeo (20:00-25:00), para probar sin esperar el partido entero.
    public string? Segment { get; set; }

    // movil: alguien graba con paneo y zoom; fija: trípode o cámara tipo Veo.
    public string Camera { get; set; } = "movil";

    // Sin GPU el analizador tardaría horas en CPU: se da por fallido con un mensaje claro.
    public bool RequireGpu { get; set; } = true;

    // Cada cuánto pide trabajo cuando la cola está vacía.
    public int PollSeconds { get; set; } = 15;

    public int TimeoutMinutes { get; set; } = 480;

    // Sin ninguna línea del analizador en este tiempo se da por colgado y se para (0 = sin vigilancia).
    public int InactivityMinutes { get; set; } = 15;
}

// Los nombres van en el orden «el nuestro, el rival». Con el acta oficial (Roster) el analizador lee los dorsales y
// sabe qué equipación es de cada lado; sin ella separa dos equipaciones y es el cuerpo técnico quien dice cuál es la suya.
public sealed record VideoAnalysisRequest(
    Guid VideoId,
    string Label,
    string VideoPath,
    string OutputFolder,
    string OurTeam,
    string RivalTeam,
    decimal? PitchLengthM,
    decimal? PitchWidthM,
    VideoAnalysisRoster? Roster = null);

// Los que jugaron según el acta oficial, por lado, con sus minutos: de qué parte es el vídeo y cuánto dura cada parte
// para pasar los minutos del acta al tiempo del vídeo. Con el acta cerrada, también el resultado y el minuto de cada gol:
// el vídeo no puede dar más goles que el acta.
public sealed record VideoAnalysisRoster(
    VideoPart Part,
    int HalfMinutes,
    IReadOnlyList<VideoAnalysisRosterTeam> Teams,
    VideoAnalysisScore? Score = null,
    IReadOnlyList<VideoAnalysisGoal>? Goals = null);

public sealed record VideoAnalysisRosterTeam(MatchSide Side, string Name, IReadOnlyList<VideoAnalysisRosterPlayer> Players);

public sealed record VideoAnalysisRosterPlayer(int ShirtNumber, string Name, bool Started, int? MinuteIn, int? MinuteOut, int Goals = 0);

public sealed record VideoAnalysisScore(int Home, int Away);

// ScoringSide es el lado al que sube el gol (el contrario del que lo marca en propia puerta).
public sealed record VideoAnalysisGoal(MatchSide ScoringSide, int Minute, int ExtraMinute = 0);

public sealed record VideoAnalysisRun(
    string OutputPath,
    string AnalyzerName,
    string AnalyzerVersion,
    IReadOnlyList<VideoAnalysisModel> Models,
    string ProposalJson,
    int Frames,
    decimal BallFramesPct,
    decimal CalibratedFramesPct,
    int AnalyzedSeconds,
    decimal? PitchLengthM,
    decimal? PitchWidthM,
    IReadOnlyDictionary<int, byte[]> Crops,
    decimal? ReadFramesPct = null);

// Un modelo con el que se analizó: para qué (jugadores, balón, campo, dorsales, apariencia), cuál, con qué entrenamiento,
// en qué motor y su huella. Los análisis de antes de que el analizador los describiera solo traen la ruta de los pesos.
public sealed record VideoAnalysisModel(string Role, string Model, string? Training = null, string? Engine = null, string? Fingerprint = null)
{
    public const int MaxModels = 20;
    public const int MaxTextLength = 200;

    private static readonly Dictionary<string, string> Roles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jugadores"] = "Jugadores",
        ["balon"] = "Balón",
        ["campo"] = "Campo",
        ["dorsales"] = "Dorsales",
        ["apariencia"] = "Apariencia",
    };

    // «Balón: RF-DETR Medium (rfdetr-balon-20261117-v2, PyTorch, huella 7ac16f16) · Campo: …», como se guarda en el análisis.
    public static string Describe(IEnumerable<VideoAnalysisModel> models)
    {
        var text = string.Join(" · ", models.Select(Describe));
        return text.Length == 0 ? "desconocidos" : text;
    }

    private static string Describe(VideoAnalysisModel model)
    {
        var details = new[] { model.Training, model.Engine, model.Fingerprint is { Length: > 0 } print ? $"huella {print}" : null }
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .ToList();
        var role = string.IsNullOrWhiteSpace(model.Role) ? "modelo" : model.Role.Trim();
        var what = string.IsNullOrWhiteSpace(model.Model) ? "desconocido" : model.Model.Trim();
        return $"{Roles.GetValueOrDefault(role, role)}: {what}" + (details.Count > 0 ? $" ({string.Join(", ", details)})" : "");
    }
}

// Lo que va contando el analizador mientras trabaja: el avance en %, su estado detallado o una línea para el registro.
public sealed record VideoAnalysisUpdate(int? Percent = null, VideoAnalysisLive? Live = null, string? Log = null);

// El estado detallado que cuenta el analizador cada pocos segundos (lo que se enseña mientras analiza). Todo es opcional:
// cada etapa cuenta lo suyo.
public sealed record VideoAnalysisLive(
    [property: Description("models (cargando los detectores), teams (separando las equipaciones), tracking (siguiendo jugadores y balón fotograma a fotograma), plays (posesión y jugadas), review (revisión con el modelo de lenguaje) o outputs (escribiendo la propuesta).")]
    string Stage,
    [property: Description("El proceso está parado de verdad (ha llegado al punto de control tras pedir la pausa).")]
    bool Paused,
    [property: Description("Segundo del vídeo por el que va.")]
    int? VideoSecond = null,
    int? FromSecond = null,
    int? ToSecond = null,
    int? Frames = null,
    int? FramesTotal = null,
    [property: Description("Jugadores de campo en el fotograma actual.")]
    int? PlayersOnScreen = null,
    [property: Description("Jugadores seguidos hasta ahora (un jugador que se pierde de vista y vuelve puede contar dos veces).")]
    int? PlayersTracked = null,
    [property: Description("% de los fotogramas analizados con el balón a la vista.")]
    decimal? BallSeenPct = null,
    [property: Description("% de los fotogramas analizados con el campo calibrado.")]
    decimal? CalibratedPct = null,
    [property: Description("Fotogramas analizados por segundo.")]
    decimal? Fps = null,
    [property: Description("Segundos de vídeo analizados por segundo de reloj (1 = tiempo real).")]
    decimal? Speed = null,
    [property: Description("Lo que calcula el analizador que le queda de esta etapa, en segundos, sin contar las pausas.")]
    int? RemainingSeconds = null,
    int? TeamSamples = null,
    int? TeamSamplesTarget = null,
    [property: Description("Colores medios de las dos equipaciones (#rrggbb), en cuanto se separan.")]
    IReadOnlyList<string>? Colors = null,
    int? Touches = null,
    int? Events = null,
    [property: Description("Segundos que ha estado en pausa en total.")]
    int? PausedSeconds = null);

// Pausar y reanudar el análisis en marcha: el trabajador lo cambia cuando se lo dice el servidor y el analizador se lo
// dice al proceso.
public sealed class VideoAnalysisControl
{
    private volatile bool _paused;

    public bool Paused => _paused;

    public event Action<bool>? Changed;

    public void Set(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        Changed?.Invoke(paused);
    }
}

public interface IVideoAnalyzer
{
    // Lanza el analizador sobre el archivo del vídeo y devuelve lo que deja (acta-propuesta.json, analisis.json y los
    // recortes). Lo que va contando (avance, estado, registro) se comunica esperando a cada aviso, y obedece a `control`
    // (pausa y reanudación) sin perder lo hecho. Lanza VideoAnalysisException con un mensaje para el cuerpo técnico si no
    // se puede analizar (sin uv, sin GPU, sin la carpeta del analizador...).
    Task<VideoAnalysisRun> AnalyzeAsync(VideoAnalysisRequest request, Func<VideoAnalysisUpdate, CancellationToken, Task> report, VideoAnalysisControl control, CancellationToken cancellationToken);
}

public sealed class VideoAnalysisException(string message) : Exception(message);

// Enlace firmado con el que el trabajador baja el archivo de un vídeo: vale para ese vídeo y hasta que caduca, y el
// servicio de vídeo además comprueba que quien lo usa tiene su análisis.
public interface IAnalyzerVideoLinks
{
    // Ruta relativa a la dirección de la app, con la caducidad y la firma en la consulta.
    string Create(Guid videoId, DateTimeOffset expiresAt);

    bool IsValid(Guid videoId, long expires, string? signature, DateTimeOffset now);
}

// La carpeta que el analizador dejó en el disco del servidor (solo cuando el trabajador escribe en el mismo volumen, como
// en FakeDatos, o de cuando el servicio de vídeo analizaba él mismo): se va con el vídeo.
public interface IVideoAnalysisOutputs
{
    Task DeleteAsync(Guid videoId, CancellationToken cancellationToken);
}
