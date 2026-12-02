using TercerTiempo.Domain.Push;

namespace TercerTiempo.Application.Abstractions.Push;

// Lo que ve la persona en la notificación y adónde lleva al tocarla. Kind y AlertId van para el navegador (agrupar y
// marcar el aviso como leído al abrirlo); el servicio push no los ve: el mensaje entero va cifrado.
public sealed record PushMessage(string Title, string Body, string Url, string Tag, string Kind, Guid? AlertId = null);

public enum PushDelivery
{
    // El servicio push del navegador lo ha aceptado.
    Delivered = 1,

    // La suscripción ya no existe (el navegador la quitó o caducó): se borra el dispositivo.
    Gone = 2,

    // Lo ha rechazado por otra razón (claves, tamaño, firma): cuenta como fallo del dispositivo.
    Rejected = 3,

    // Fallo pasajero (sin red, demasiadas peticiones, el servicio caído): se puede volver a intentar.
    Retry = 4,
}

public interface IPushSender
{
    // Hay claves VAPID válidas: sin ellas no se puede suscribir ningún navegador ni mandar nada.
    bool IsConfigured { get; }

    Task<PushDelivery> SendAsync(PushDevice device, PushMessage message, CancellationToken cancellationToken = default);
}
