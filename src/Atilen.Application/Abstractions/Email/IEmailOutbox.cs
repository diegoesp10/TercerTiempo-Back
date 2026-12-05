namespace Atilen.Application.Abstractions.Email;

// Un correo para una persona, en texto y en HTML: cada programa de correo enseña el que puede. ReplyTo, a quién van las
// respuestas (el acuerdo de un cambio de horario se contesta a los dos clubes, no a la app).
public sealed record EmailMessage(string To, string Subject, string Text, string Html, IReadOnlyList<string>? ReplyTo = null);

// Los correos salen por detrás, en orden y con reintentos: quien los pide no espera al servidor de correo, y una petición
// tarda lo mismo mande un correo o no (pedir el enlace de una contraseña nueva no dice así si la cuenta existe).
public interface IEmailOutbox
{
    // false con el envío sin configurar: sin Email:WebUrl, o Email:Provider = smtp sin servidor, sin remitente o sin el
    // usuario del servidor (en pruebas sin usuario sí: van todos a la carpeta).
    bool Available { get; }

    // false si no se ha podido encolar: el envío sin configurar o la cola llena.
    bool Enqueue(EmailMessage message);

    // Dirección de una página de la web para un enlace de un correo («/contrasena-nueva#...»). Sale de la configuración
    // (Email:WebUrl), nunca de la petición: así nadie puede hacer que el enlace lleve a otra web.
    string WebLink(string pathAndFragment);
}
