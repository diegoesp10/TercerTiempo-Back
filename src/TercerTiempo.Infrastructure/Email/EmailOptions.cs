using MailKit.Security;

namespace TercerTiempo.Infrastructure.Email;

// Envío de correo (sección Email de appsettings.{Entorno}.json). Provider "folder" (desarrollo y datos falsos) no manda
// nada: deja cada correo como .eml en Folder para abrirlo y probar sus enlaces. Provider "smtp" lo manda por el servidor
// de Smtp; sin servidor o sin remitente no sale ningún correo y «¿Has olvidado tu contraseña?» responde que ahora no se
// pueden mandar. El usuario y la contraseña del servidor nunca van en el repositorio: user-secrets o variables de
// entorno (Email__Smtp__UserName, Email__Smtp__Password).
public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public const string FolderProvider = "folder";
    public const string SmtpProvider = "smtp";

    // Remitente de la carpeta cuando no se pone otro: nunca sale de este equipo.
    public const string FolderDefaultFrom = "no-responder@tercertiempo.test";

    public string Provider { get; set; } = SmtpProvider;

    // Remitente (no-responder@...): de un dominio que el proveedor tenga autorizado (SPF, DKIM y DMARC), o los correos
    // acaban en spam.
    public string From { get; set; } = "";

    public string FromName { get; set; } = "Tercer Tiempo";

    // Dirección pública de la web (https://...), para los enlaces de los correos.
    public string WebUrl { get; set; } = "";

    public string Folder { get; set; } = "data/mail";

    // Correos esperando a salir; con la cola llena, lo que llega no se encola (y quien lo pide puede volver a pedirlo).
    public int QueueCapacity { get; set; } = 500;

    public SmtpEmailOptions Smtp { get; set; } = new();

    public bool IsFolder => string.Equals(Provider?.Trim(), FolderProvider, StringComparison.OrdinalIgnoreCase);

    public bool IsSmtp => string.Equals(Provider?.Trim(), SmtpProvider, StringComparison.OrdinalIgnoreCase);

    public string Sender => IsFolder && string.IsNullOrWhiteSpace(From) ? FolderDefaultFrom : From.Trim();

    // Por qué no se puede mandar ningún correo con esta configuración; null si se puede.
    public string? Problem()
    {
        if (!Uri.TryCreate(WebUrl?.Trim(), UriKind.Absolute, out var web) || (web.Scheme != Uri.UriSchemeHttps && web.Scheme != Uri.UriSchemeHttp))
            return "falta Email:WebUrl, la dirección pública de la web para los enlaces de los correos";
        if (IsFolder) return null;
        if (!IsSmtp) return $"Email:Provider tiene que ser {FolderProvider} o {SmtpProvider}";
        if (string.IsNullOrWhiteSpace(Smtp.Host)) return "falta Email:Smtp:Host, el servidor de correo";
        if (string.IsNullOrWhiteSpace(From) || !From.Contains('@')) return "falta Email:From, el remitente";
        if (Smtp.Security is not (SecureSocketOptions.StartTls or SecureSocketOptions.SslOnConnect))
            return "Email:Smtp:Security tiene que ser StartTls (puerto 587) o SslOnConnect (puerto 465): nunca sin cifrar";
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
