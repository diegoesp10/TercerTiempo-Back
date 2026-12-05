using System.ComponentModel;

namespace Atilen.Application.Abstractions.Email;

// El logotipo de la cabecera va dentro del propio correo (imagen relacionada por su Content-ID), no enlazado a la web:
// así se ve aunque el programa de correo bloquee las imágenes de fuera, y también con la web en local.
public static class EmailBranding
{
    public const string LogoContentId = "logo@atilen";
}

public enum EmailOutcome
{
    Sent,
    Saved,
    Failed,
}

public sealed record EmailSetupDto(
    [property: Description("folder: no sale ninguno, todos se guardan en la carpeta del servidor; test: pruebas, solo salen los de la lista (onlyTo) y solo con el usuario del servidor puesto, el resto a la carpeta; live: salen todos por el servidor.")]
    string Mode,
    [property: Description("Servidor SMTP con su puerto y cifrado; null sin servidor.")]
    string? Server,
    [property: Description("Remitente con el que salen.")]
    string Sender,
    [property: Description("A dónde van las respuestas de los correos que no dicen otra cosa; null = al remitente.")]
    string? ReplyTo,
    [property: Description("Direcciones o dominios («@atilen.com») a los que sí salen en pruebas; vacía fuera de pruebas.")]
    IReadOnlyList<string> OnlyTo,
    [property: Description("Si hay usuario del servidor (la contraseña nunca se enseña).")]
    bool HasCredentials,
    [property: Description("Por qué no puede salir ningún correo con esta configuración; null si pueden salir.")]
    string? Problem);

public sealed record EmailDeliveryResult(EmailOutcome Outcome, string Detail);

// Mandar un correo en el momento, sin la cola y sin reintentos, para saber al instante si sale (la prueba del
// administrador). Lo normal es la cola (IEmailOutbox).
public interface IEmailDelivery
{
    EmailSetupDto Setup();

    Task<EmailDeliveryResult> SendNowAsync(EmailMessage message, CancellationToken cancellationToken);
}
