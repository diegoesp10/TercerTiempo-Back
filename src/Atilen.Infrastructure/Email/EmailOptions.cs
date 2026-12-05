using MailKit.Security;

namespace Atilen.Infrastructure.Email;

public enum EmailRoute
{
    Server,
    Folder,
}

// Envío de correo (sección Email de appsettings.{Entorno}.json). Provider "folder" no manda nada: deja cada correo como
// .eml en Folder para abrirlo y probar sus enlaces. Provider "smtp" lo manda por el servidor de Smtp; sin servidor, sin
// remitente o sin usuario no sale ningún correo y «¿Has olvidado tu contraseña?» responde que ahora no se pueden mandar.
// Con OnlyTo (desarrollo y datos falsos) son pruebas con el servidor de verdad: solo salen los correos a esas direcciones
// o dominios, y solo con el usuario del servidor puesto; los demás, a la carpeta (las cuentas inventadas nunca reciben
// nada). El usuario y la contraseña del servidor nunca van en el repositorio: user-secrets o variables de entorno
// (Email__Smtp__UserName, Email__Smtp__Password; en Docker, TT_SMTP_USER y TT_SMTP_PASSWORD).
public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public const string FolderProvider = "folder";
    public const string SmtpProvider = "smtp";

    // Remitente de la carpeta cuando no se pone otro: nunca sale de este equipo.
    public const string FolderDefaultFrom = "no-responder@atilen.test";

    public string Provider { get; set; } = SmtpProvider;

    // Remitente (no-responder@...): de un dominio que el proveedor tenga autorizado (SPF, DKIM y DMARC), o los correos
    // acaban en spam.
    public string From { get; set; } = "";

    public string FromName { get; set; } = "Atilen";

    // A dónde van las respuestas de los correos que no dicen otra cosa (el soporte); vacío = al remitente.
    public string ReplyTo { get; set; } = "";

    // Pruebas con el servidor de verdad: direcciones completas o dominios («@atilen.com») a los que sí sale el correo.
    // Vacía = salen todos (piloto y publicación). Cada elemento puede llevar varias separadas por comas: así se añaden
    // desde el .env direcciones propias (TT_EMAIL_TEST_TO) sin ponerlas en el repositorio.
    public List<string> OnlyTo { get; set; } = [];

    // Dirección pública de la web (https://...), para los enlaces de los correos.
    public string WebUrl { get; set; } = "";

    public string Folder { get; set; } = "data/mail";

    // Correos esperando a salir; con la cola llena, lo que llega no se encola (y quien lo pide puede volver a pedirlo).
    public int QueueCapacity { get; set; } = 500;

    public SmtpEmailOptions Smtp { get; set; } = new();

    public bool IsFolder => string.Equals(Provider?.Trim(), FolderProvider, StringComparison.OrdinalIgnoreCase);

    public bool IsSmtp => string.Equals(Provider?.Trim(), SmtpProvider, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<string> TestRecipients =>
    [
        .. OnlyTo
            .SelectMany(entry => (entry ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    public bool IsTestMode => IsSmtp && TestRecipients.Count > 0;

    public bool HasCredentials => !string.IsNullOrWhiteSpace(Smtp.UserName);

    public string Sender => IsFolder && string.IsNullOrWhiteSpace(From) ? FolderDefaultFrom : From.Trim();

    // folder, test o live: lo que enseña la administración.
    public string Mode => IsFolder || (IsTestMode && !HasCredentials) ? "folder" : IsTestMode ? "test" : "live";

    // Por dónde sale un correo a esta dirección y, si se queda en la carpeta, por qué.
    public (EmailRoute Route, string? Why) RouteFor(string address)
    {
        if (!IsSmtp) return (EmailRoute.Folder, "el envío está en modo carpeta: no sale ningún correo");
        if (!IsTestMode) return (EmailRoute.Server, null);
        if (!HasCredentials) return (EmailRoute.Folder, "pruebas sin el usuario del servidor (TT_SMTP_USER): no sale ningún correo");
        return Allows(address)
            ? (EmailRoute.Server, null)
            : (EmailRoute.Folder, $"pruebas: solo salen los correos a {string.Join(", ", TestRecipients)}");
    }

    public bool Allows(string address)
    {
        var target = address.Trim();
        return TestRecipients.Any(entry => entry.StartsWith('@')
            ? target.EndsWith(entry, StringComparison.OrdinalIgnoreCase) && target.Length > entry.Length
            : string.Equals(target, entry, StringComparison.OrdinalIgnoreCase));
    }

    // Por qué no se puede mandar ningún correo con esta configuración; null si se puede.
    public string? Problem()
    {
        if (!Uri.TryCreate(WebUrl?.Trim(), UriKind.Absolute, out var web) || (web.Scheme != Uri.UriSchemeHttps && web.Scheme != Uri.UriSchemeHttp))
            return "falta Email:WebUrl, la dirección pública de la web para los enlaces de los correos";
        if (IsFolder) return null;
        if (!IsSmtp) return $"Email:Provider tiene que ser {FolderProvider} o {SmtpProvider}";
        // En pruebas sin usuario todo va a la carpeta: no hace falta nada más.
        if (IsTestMode && !HasCredentials) return null;
        if (string.IsNullOrWhiteSpace(Smtp.Host)) return "falta Email:Smtp:Host, el servidor de correo";
        if (string.IsNullOrWhiteSpace(From) || !From.Contains('@')) return "falta Email:From, el remitente";
        if (Smtp.Security is not (SecureSocketOptions.StartTls or SecureSocketOptions.SslOnConnect))
            return "Email:Smtp:Security tiene que ser StartTls (puerto 587) o SslOnConnect (puerto 465): nunca sin cifrar";
        if (!HasCredentials) return "falta Email:Smtp:UserName, el usuario del servidor (en Docker, TT_SMTP_USER)";
        return null;
    }
}

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = "";

    public int Port { get; set; } = 587;

    // StartTls (587) o SslOnConnect (465). Sin cifrar no se manda: el usuario y la contraseña irían a la vista.
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.StartTls;

    public string UserName { get; set; } = "";

    public string Password { get; set; } = "";

    public int TimeoutSeconds { get; set; } = 30;
}
