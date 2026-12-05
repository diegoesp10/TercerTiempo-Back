using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Push;
using Atilen.Domain.Alerts;

namespace Atilen.Application.Push;

public sealed class PushOptions
{
    public const string SectionName = "WebPush";

    // Contacto del servidor para los servicios push (mailto: o https:), dentro de la firma VAPID. Safari lo exige.
    public string Subject { get; set; } = "";

    // Claves VAPID (P-256) en base64url: la pública la usa el navegador para suscribirse; la privada firma cada envío y no
    // sale del servidor. Nunca en el repositorio: secretos de usuario en desarrollo y variables de entorno en Docker.
    public string PublicKey { get; set; } = "";
    public string PrivateKey { get; set; } = "";

    // Servicios push a los que se manda (el dominio o un subdominio suyo): Chrome y Android (Google), Firefox (Mozilla),
    // Safari (Apple) y Edge en Windows (Microsoft). Cualquier otra dirección se rechaza al suscribirse.
    public string[] AllowedHosts { get; set; } =
        ["fcm.googleapis.com", "android.googleapis.com", "push.services.mozilla.com", "push.apple.com", "notify.windows.com"];

    // Horas que el servicio push guarda una notificación si el dispositivo está apagado o sin red.
    public int TimeToLiveHours { get; set; } = 24;

    // Los avisos con más horas que estas ya no salen como notificación (si el proceso estuvo parado, por ejemplo).
    public int MaxAgeHours { get; set; } = 12;

    public bool IsAllowedHost(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && AllowedHosts.Any(host => !string.IsNullOrWhiteSpace(host)
            && (uri.Host.Equals(host.Trim(), StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith("." + host.Trim(), StringComparison.OrdinalIgnoreCase)));
}

// Los tipos de aviso que pueden llegar a cada tipo de cuenta, con lo que se enseña en los ajustes de las notificaciones.
public static class PushKinds
{
    public sealed record Entry(AlertKind Kind, string Label, string Description);

    private static readonly Entry LicenseExpiring = new(AlertKind.LicenseExpiring, "Licencia",
        "Cuando tu licencia está a punto de acabar sin renovarse.");
    private static readonly Entry PassRequest = new(AlertKind.PassRequest, "Solicitudes de pases",
        "Cuando alguien pide acceso al acta interna o al vídeo de un partido del club.");
    private static readonly Entry PassRequestAnswered = new(AlertKind.PassRequestAnswered, "Respuestas a tus solicitudes",
        "Cuando el club contesta a tu solicitud de un pase.");
    private static readonly Entry PassReceived = new(AlertKind.PassReceived, "Pases recibidos",
        "Cuando te mandan un pase para ver el acta interna o el vídeo de un partido.");
    // Las convocatorias son solo de partidos (se firman); los entrenamientos van aparte: se cita a toda la plantilla y no
    // se firman.
    private static readonly Entry MatchCallUp = new(AlertKind.MatchCallUp, "Convocatorias de partido",
        "Cuando te convocan a un partido, para firmar la convocatoria, o la cambian.");
    private static readonly Entry MatchNotCalledUp = new(AlertKind.MatchNotCalledUp, "No convocado",
        "Cuando se publica la convocatoria de un partido y no entras en ella.");
    private static readonly Entry TrainingCall = new(AlertKind.TrainingCall, "Entrenamientos",
        "Cuando te citan a entrenar o una sesión cambia o se anula. No son convocatorias: no se firman.");
    private static readonly Entry TrainingAbsence = new(AlertKind.TrainingAbsence, "Faltas a los entrenamientos",
        "Cuando un jugador avisa de que no va a un entrenamiento.");
    private static readonly Entry CallUpShort = new(AlertKind.CallUpShort, "Convocatoria incompleta",
        "Cuando se envía una convocatoria sin llegar al número de convocados.");
    private static readonly Entry CallUpDue = new(AlertKind.CallUpDue, "Convocatoria por enviar",
        "El día antes del próximo partido, si su convocatoria sigue sin enviarse.");
    private static readonly Entry LeagueSuspension = new(AlertKind.LeagueSuspension, "Sanciones",
        "Cuando el comité de competición pone partidos de sanción.");
    private static readonly Entry InjuryProposal = new(AlertKind.InjuryProposal, "Posibles lesiones",
        "Cuando la crónica de un partido cuenta que un jugador de la plantilla se lesionó.");
    private static readonly Entry VideoStorageLow = new(AlertKind.VideoStorageLow, "Espacio de vídeo",
        "Cuando los vídeos del club pasan del 80 % o del 95 % de su espacio, o un vídeo no cabe.");
    private static readonly Entry MatchReschedule = new(AlertKind.MatchReschedule, "Cambios de horario",
        "Cuando el otro equipo propone, acepta o rechaza un cambio de horario de un partido, te escribe sobre él, o la federación lo aplica.");

    public static IReadOnlyList<Entry> For(AccountType? type) => type switch
    {
        AccountType.Player => [MatchCallUp, MatchNotCalledUp, TrainingCall, LeagueSuspension, PassReceived, PassRequestAnswered, LicenseExpiring],
        AccountType.Coach => [TrainingAbsence, CallUpDue, CallUpShort, MatchReschedule, InjuryProposal, LeagueSuspension, PassReceived, PassRequestAnswered, LicenseExpiring],
        AccountType.Club => [PassRequest, TrainingAbsence, CallUpDue, CallUpShort, MatchReschedule, InjuryProposal, LeagueSuspension, PassReceived, PassRequestAnswered, LicenseExpiring, VideoStorageLow],
        _ => [],
    };
}

// El texto de cada notificación. Sale en la pantalla de bloqueo, a la vista de cualquiera que tenga el móvil delante: lo
// que toca la salud (una posible lesión) o lo que el jugador cuenta de sí mismo (el motivo de una falta) no va en ella,
// solo en la app.
public static class PushContent
{
    public const string TestKind = "Test";

    public static PushMessage For(Alert alert)
    {
        var url = string.IsNullOrWhiteSpace(alert.Link) ? "/" : alert.Link;
        var tag = TagFor(alert.Key);
        return alert.Kind switch
        {
            AlertKind.InjuryProposal => new PushMessage("Posible lesión en un partido",
                "La crónica de un partido cuenta que un jugador de la plantilla se lesionó. Ábrelo para registrarla o descartarla.",
                url, tag, alert.Kind.ToString(), alert.Id),
            AlertKind.TrainingAbsence => new PushMessage(alert.Title,
                "Avisa de que no va al entrenamiento. Ábrelo para ver la sesión y el motivo.",
                url, tag, alert.Kind.ToString(), alert.Id),
            _ => new PushMessage(alert.Title, alert.Message, url, tag, alert.Kind.ToString(), alert.Id),
        };
    }

    public static PushMessage Test() =>
        new("Notificaciones activadas", "Así te llegarán los avisos de Atilen en este dispositivo.", "/", "prueba", TestKind);

    // La etiqueta agrupa en el dispositivo las notificaciones de lo mismo: la clave del aviso sin la marca de tiempo con la
    // que se repite (una convocatoria cambiada sustituye a la anterior en vez de apilarse).
    public static string TagFor(string key)
    {
        var cut = key.LastIndexOf(':');
        var stamp = cut < 0 ? "" : key[(cut + 1)..];
        return stamp.Length >= 15 && stamp.All(char.IsAsciiDigit) ? key[..cut] : key;
    }
}
