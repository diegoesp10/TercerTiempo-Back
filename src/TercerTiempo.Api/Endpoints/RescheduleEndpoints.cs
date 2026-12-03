using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Repository.Reschedules;

namespace TercerTiempo.Api.Endpoints;

internal static class RescheduleEndpoints
{
    public static IEndpointRouteBuilder MapRescheduleEndpoints(this IEndpointRouteBuilder app)
    {
        // Cambio de horario de un partido: entre la cuenta del club y los técnicos vigentes con licencia de los dos equipos.
        var group = app.MapGroup("/api/matches/{matchId:guid}/reschedule").WithTags("Cambios de horario").RequireAuthorization();

        group.MapGet("/", (Guid matchId, IReschedulesRepository reschedules, CancellationToken ct) => reschedules.GetAsync(matchId, ct))
            .WithName("GetMatchReschedule")
            .WithSummary("Cambio de horario de un partido")
            .WithDescription("Solo la cuenta del club o un técnico vigente de uno de los dos equipos (el administrador, solo para leer). La solicitud abierta (en negociación o con acuerdo sin aplicar) con toda su conversación y lo que quien mira puede hacer en ella, las anteriores, si puede abrir una ahora (y por qué no), y si la liga tiene correo de la federación. El estado sale al día con el calendario de la liga. stamp es la huella para GET …/stamp.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/stamp", (Guid matchId, IReschedulesRepository reschedules, CancellationToken ct) => reschedules.GetStampAsync(matchId, ct))
            .WithName("GetMatchRescheduleStamp")
            .WithSummary("Huella del cambio de horario de un partido")
            .WithDescription("Cambia con cualquier solicitud nueva, línea de la conversación o cambio de estado, y con lo que el calendario cambie del partido: la página la pregunta a menudo y solo pide lo entero si cambia. Fuera del límite de llamadas por ruta.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", (Guid matchId, RescheduleProposalRequest request, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.OpenAsync(matchId, request, ct))
            .WithName("OpenMatchReschedule")
            .WithSummary("Pedir un cambio de horario")
            .WithDescription("La cuenta del club o un técnico vigente de uno de los dos equipos, con la licencia del club vigente, para un partido programado y sin empezar, o aplazado. Abre la solicitud con la primera propuesta y avisa al club y al cuerpo técnico del otro equipo (campanita y notificación push). 409 reschedule.already_open si ya hay una abierta y reschedule.other_team_unavailable si el otro equipo no tiene club con licencia en la app.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{rescheduleId:guid}/proposals", (Guid matchId, Guid rescheduleId, RescheduleProposalRequest request, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.ProposeAsync(matchId, rescheduleId, request, ct))
            .WithName("ProposeMatchReschedule")
            .WithSummary("Proponer otra fecha y hora")
            .WithDescription("Mientras se negocia, cualquiera de los dos equipos: una contrapropuesta o un cambio de la propia. La última es la que está sobre la mesa y la tiene que aceptar el otro equipo.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{rescheduleId:guid}/accept", (Guid matchId, Guid rescheduleId, RescheduleAcceptRequest request, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.AcceptAsync(matchId, rescheduleId, request, ct))
            .WithName("AcceptMatchReschedule")
            .WithSummary("Aceptar la propuesta del otro equipo")
            .WithDescription("Con confirmed: true. Deja el acuerdo hecho y, si el ámbito de la liga tiene correo de la federación y el envío de correo está disponible, se lo manda (con copia y respuesta a los dos clubes, sin los mensajes de la conversación); si no, queda para presentarlo a mano. La fecha del partido no cambia en la app hasta que el calendario de la liga la publique. 409 reschedule.proposal_changed si la propuesta ya no es la última.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{rescheduleId:guid}/end", (Guid matchId, Guid rescheduleId, RescheduleMessageRequest? request, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.EndAsync(matchId, rescheduleId, request, ct))
            .WithName("EndMatchReschedule")
            .WithSummary("Cerrar sin acuerdo")
            .WithDescription("Mientras se negocia: el equipo que la pidió la retira; el otro la rechaza. El partido se queda como estaba.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{rescheduleId:guid}/cancel", (Guid matchId, Guid rescheduleId, RescheduleCancelRequest request, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.CancelAsync(matchId, rescheduleId, request, ct))
            .WithName("CancelMatchReschedule")
            .WithSummary("Anular el acuerdo")
            .WithDescription("Con confirmed: true, cualquiera de los dos equipos, mientras la federación no lo haya aplicado. Si ya estaba enviado, hay que avisar a la federación por otra vía.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{rescheduleId:guid}/messages", (Guid matchId, Guid rescheduleId, RescheduleTextRequest request, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.SayAsync(matchId, rescheduleId, request, ct))
            .WithName("SayMatchReschedule")
            .WithSummary("Escribir al otro equipo")
            .WithDescription("Con la solicitud abierta. El mensaje queda en la conversación entre los dos clubes y avisa al otro equipo; nunca va a la federación.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{rescheduleId:guid}/send", (Guid matchId, Guid rescheduleId, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.SendAsync(matchId, rescheduleId, ct))
            .WithName("SendMatchReschedule")
            .WithSummary("Enviar el acuerdo a la federación")
            .WithDescription("Con acuerdo y sin enviar (por ejemplo, porque al aceptarlo la liga aún no tenía correo de la federación). 409 reschedule.federation_unavailable si sigue sin correo o sin envío de correo.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{rescheduleId:guid}/presented", (Guid matchId, Guid rescheduleId, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.MarkPresentedAsync(matchId, rescheduleId, ct))
            .WithName("MarkMatchReschedulePresented")
            .WithSummary("Apuntar que el acuerdo se ha presentado a mano")
            .WithDescription("Con acuerdo y sin enviar: uno de los clubes lo ha presentado él en la federación (con el acuerdo impreso o por su cuenta).")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapGet("/api/reschedules/mine", (IReschedulesRepository reschedules, CancellationToken ct) => reschedules.ListMineAsync(ct))
            .WithTags("Cambios de horario")
            .RequireAuthorization()
            .WithName("ListMyReschedules")
            .WithSummary("Mis cambios de horario")
            .WithDescription("Para la cuenta del club (sus equipos) o un técnico (sus plantillas vigentes), con la licencia del club de cada equipo: las solicitudes abiertas y las cerradas en los últimos 14 días, primero las que esperan su respuesta. Las demás cuentas reciben la lista vacía.");

        var admin = app.MapGroup("/api/admin/federation-contacts").WithTags("Admin").RequireAuthorization(AuthClaims.AdminPolicy);

        admin.MapGet("/", (IReschedulesRepository reschedules, CancellationToken ct) => reschedules.ListFederationContactsAsync(ct))
            .WithName("ListFederationContacts")
            .WithSummary("Correos de la federación por ámbito")
            .WithDescription("Solo administradores. Cada ámbito con el correo al que la app manda los cambios de horario acordados de sus ligas (sin correo, los clubes imprimen el acuerdo y lo presentan ellos).");

        admin.MapPut("/{territoryId:guid}", (Guid territoryId, FederationContactRequest request, IReschedulesRepository reschedules, CancellationToken ct) =>
                reschedules.SetFederationContactAsync(territoryId, request, ct))
            .WithName("SetFederationContact")
            .WithSummary("Poner o quitar el correo de la federación de un ámbito")
            .WithDescription("Solo administradores. Con email vacío se quita. Devuelve la lista entera.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
