using TercerTiempo.Domain.Alerts;
using TercerTiempo.Repository.Push;

namespace TercerTiempo.Api.Endpoints;

internal sealed record PushSubscriptionRequest(string Endpoint, string P256dh, string Auth, string? Label);

internal sealed record PushDeviceRequest(string Endpoint, string Auth);

internal sealed record PushRenewRequest(string OldEndpoint, string OldAuth, string Endpoint, string P256dh, string Auth);

internal sealed record PushKindRequest(AlertKind Kind, bool Enabled);

internal sealed record PushTestRequest(string Endpoint);

internal static class PushEndpoints
{
    public static IEndpointRouteBuilder MapPushEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/push").WithTags("Notificaciones push");

        group.MapGet("/config", (IPushRepository push, CancellationToken ct) => push.GetConfigAsync(ct))
            .AllowAnonymous()
            .WithName("GetPushConfig")
            .WithSummary("Si hay notificaciones push y la clave pública VAPID")
            .WithDescription("Sin sesión: la usa también el service worker cuando el navegador cambia la suscripción por su cuenta.");

        group.MapGet("/", (IPushRepository push, CancellationToken ct) => push.GetSettingsAsync(ct))
            .RequireAuthorization()
            .WithName("GetPushSettings")
            .WithSummary("Ajustes de las notificaciones push de la cuenta")
            .WithDescription("Los tipos de aviso que pueden llegar a la cuenta, cada uno activado o silenciado, y los navegadores que los reciben. Lo silenciado sigue llegando a la campanita.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/devices", (PushSubscriptionRequest request, IPushRepository push, CancellationToken ct) =>
                push.SubscribeAsync(request.Endpoint, request.P256dh, request.Auth, request.Label, ct))
            .RequireAuthorization()
            .WithName("SubscribePush")
            .WithSummary("Activar las notificaciones push en este navegador")
            .WithDescription("Guarda la suscripción del navegador (PushManager.subscribe) para la cuenta. Un navegador recibe las de una sola cuenta: la última que las activa. Solo se admiten los servicios push de Google, Mozilla, Apple y Microsoft.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/devices/check", (PushDeviceRequest request, IPushRepository push, CancellationToken ct) =>
                push.CheckAsync(request.Endpoint, request.Auth, ct))
            .RequireAuthorization()
            .WithName("CheckPushDevice")
            .WithSummary("Comprobar de quién es la suscripción de este navegador")
            .WithDescription("Al entrar: Mine si recibe las de esta cuenta; Released si eran de otra cuenta (se desvincula y hay que activarlas de nuevo); Unknown si el servidor no la tiene.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapDelete("/devices/{deviceId:guid}", (Guid deviceId, IPushRepository push, CancellationToken ct) => push.RemoveDeviceAsync(deviceId, ct))
            .RequireAuthorization()
            .WithName("RemovePushDevice")
            .WithSummary("Dejar de mandar notificaciones a uno de tus dispositivos")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/unsubscribe", async (PushDeviceRequest request, IPushRepository push, CancellationToken ct) =>
            {
                await push.UnsubscribeAsync(request.Endpoint, request.Auth, ct);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .WithName("UnsubscribePush")
            .WithSummary("Desactivar las notificaciones push de este navegador")
            .WithDescription("Sin sesión (al salir de la cuenta el token puede haber caducado): basta con la suscripción y su secreto (keys.auth). Contesta 204 siempre.")
            .ProducesValidationProblem();

        group.MapPost("/renew", async (PushRenewRequest request, IPushRepository push, CancellationToken ct) =>
            {
                await push.RenewAsync(request.OldEndpoint, request.OldAuth, request.Endpoint, request.P256dh, request.Auth, ct);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .WithName("RenewPush")
            .WithSummary("Cambiar la suscripción de un navegador por la nueva")
            .WithDescription("Sin sesión: lo llama el service worker (pushsubscriptionchange) con la suscripción anterior y su secreto, y la nueva. Contesta 204 siempre.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapPut("/kinds", (PushKindRequest request, IPushRepository push, CancellationToken ct) => push.SetKindAsync(request.Kind, request.Enabled, ct))
            .RequireAuthorization()
            .WithName("SetPushKind")
            .WithSummary("Activar o silenciar un tipo de aviso como notificación push")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/test", (PushTestRequest request, IPushRepository push, CancellationToken ct) => push.SendTestAsync(request.Endpoint, ct))
            .RequireAuthorization()
            .WithName("SendTestPush")
            .WithSummary("Mandar una notificación de prueba a este navegador")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }
}
