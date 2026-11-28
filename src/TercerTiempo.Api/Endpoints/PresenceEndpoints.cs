using System.ComponentModel;
using TercerTiempo.Repository.Alerts;
using TercerTiempo.Repository.Presence;

namespace TercerTiempo.Api.Endpoints;

internal static class PresenceEndpoints
{
    public sealed record PresenceRequest(string? Path);

    public sealed record PresencePulse(
        [property: Description("Huella de los avisos de la cuenta: si no coincide con el stamp de los que tiene la campanita, hay que volver a pedirlos.")]
        string AlertsStamp);

    public static IEndpointRouteBuilder MapPresenceEndpoints(this IEndpointRouteBuilder app)
    {
        // Sin filtro de licencia: cualquier cuenta con la web abierta cuenta como gente en sesión. Tampoco exige sesión: el
        // latido es como la web se entera de que la suya ha dejado de valer (204), sin un 401 en la consola del navegador.
        var group = app.MapGroup("/api/presence").WithTags("Sesión");

        group.MapPost("/", async (PresenceRequest request, HttpContext http, IPresenceRepository presence, IAlertsRepository alerts, CancellationToken ct) =>
                await presence.RecordAsync(request.Path, http.Request.Headers.UserAgent.ToString(), ct)
                    ? Results.Ok(new PresencePulse(await alerts.GetStampAsync(ct)))
                    : Results.NoContent())
            .WithName("RecordPresence")
            .WithSummary("Latido de la sesión")
            .WithDescription("La web lo manda cada minuto mientras la pestaña está a la vista, al cambiar de página y al volver a la pestaña, con la página en la que está. Sirve para la lista de gente en sesión de la administración (no guarda nada en la base de datos) y devuelve la huella de los avisos de la cuenta (una consulta): la campanita solo vuelve a pedirlos cuando no coincide con la suya. Sin una sesión de cuenta que valga (token caducado, de antes de cambiar la contraseña o el del administrador) responde 204 sin contenido y no apunta nada: la web cierra entonces la sesión guardada.")
            .Produces<PresencePulse>()
            .Produces(StatusCodes.Status204NoContent);

        group.MapDelete("/", async (IPresenceRepository presence, CancellationToken ct) =>
            {
                await presence.EndAsync(ct);
                return Results.NoContent();
            })
            .WithName("EndPresence")
            .WithSummary("Fin de la sesión")
            .WithDescription("Al salir de la cuenta: la sesión deja de aparecer al momento en la lista de gente en sesión. Sin una sesión que valga no hay nada que quitar, y también responde 204.")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }
}
