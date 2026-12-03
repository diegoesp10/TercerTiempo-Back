using TercerTiempo.Application.Attendance;
using TercerTiempo.Repository.Attendance;

namespace TercerTiempo.Api.Endpoints;

internal static class AttendanceEndpoints
{
    public static IEndpointRouteBuilder MapAttendanceEndpoints(this IEndpointRouteBuilder app)
    {
        // Taquilla: gente y entradas de los partidos en casa de los equipos del club. Solo la cuenta de club la ve y la apunta.
        var group = app.MapGroup("/api/clubs/me/attendance").WithTags("Taquilla").RequireAuthorization();

        group.MapGet("/", (Guid? teamId, IAttendanceRepository attendance, CancellationToken ct) => attendance.GetClubAttendanceAsync(teamId, ct))
            .WithName("GetClubAttendance")
            .WithSummary("Taquilla de los partidos en casa del club")
            .WithDescription("Solo cuentas de club. Los partidos en casa de sus equipos (o del equipo teamId) en la temporada que se está viendo, los de liga y los propios (own: amistosos, copa, torneos... con sus fechas en la temporada o, si es la que está en curso, después), del más reciente al más antiguo y sin los cancelados (salvo que tengan taquilla), con lo apuntado de cada uno: personas (con entrada y sin ella), entradas por tipo y precio, recaudación, notas, si la taquilla en directo está abierta y si hoy se puede abrir. lastTickets son los tipos y precios de la última taquilla, para proponerlos en la siguiente.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("/matches/{matchId:guid}", (Guid matchId, MatchAttendanceRequest request, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.RecordAsync(matchId, request, ct))
            .WithName("RecordMatchAttendance")
            .WithSummary("Apuntar o corregir a mano la taquilla de un partido")
            .WithDescription("Solo cuentas de club, para partidos en casa de sus equipos desde el día del partido y con la taquilla cerrada. Guarda entera la taquilla (personas sin entrada, tipos de entrada con su precio en céntimos y las vendidas en total, notas): las cifras quedan como vienen, con los toques de la puerta ya dentro, y las líneas que no vienen se borran. Con stamp, 409 attendance.changed si ha cambiado entretanto.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/matches/{matchId:guid}", (Guid matchId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.DeleteAsync(matchId, ct))
            .WithName("DeleteMatchAttendance")
            .WithSummary("Borrar la taquilla de un partido")
            .WithDescription("Solo cuentas de club y con la taquilla cerrada: borra lo apuntado, los toques de la puerta y su enlace. Devuelve el partido sin taquilla.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/export", async (Guid? teamId, Guid[]? matchId, IAttendanceRepository attendance, CancellationToken ct) =>
            {
                var file = await attendance.ExportAsync(teamId, matchId, ct);
                return Results.File(file.Content, "text/csv; charset=utf-8", file.FileName);
            })
            .WithName("ExportClubAttendance")
            .WithSummary("Exportar la taquilla")
            .WithDescription("Solo cuentas de club. Hoja CSV para Excel (punto y coma, coma decimal, UTF-8 con BOM) con una fila por tipo de entrada de cada partido en casa con taquilla y una fila final de totales. Sin matchId, toda la temporada que se está viendo (o la del equipo teamId); con uno o varios matchId (matchId=…&matchId=…, hasta 200), solo esos partidos, de los que tengan taquilla apuntada. El nombre del archivo dice el partido (uno) o la temporada y cuántos (varios).")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // Partidos propios del club (amistosos, copa, torneos u otros): los que no trae la liga, para llevar su taquilla.
        var own = group.MapGroup("/own-matches");

        own.MapPost("/", (OwnMatchRequest request, IAttendanceRepository attendance, CancellationToken ct) => attendance.CreateOwnMatchAsync(request, ct))
            .WithName("CreateOwnMatch")
            .WithSummary("Añadir un partido propio a la taquilla")
            .WithDescription("Solo cuentas de club. Un partido en casa que no trae la liga (amistoso, copa, torneo u otro), de uno de sus equipos, con el rival escrito a mano o un nombre (al menos uno de los dos), la fecha y hora (entre hace un año y dentro de un año) y el campo si no es el de siempre. No cuenta en la liga ni en las estadísticas: solo para su taquilla, que funciona como la de cualquier partido en casa. Devuelve su fila de la taquilla (own con sus datos).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        own.MapPut("/{id:guid}", (Guid id, OwnMatchRequest request, IAttendanceRepository attendance, CancellationToken ct) => attendance.UpdateOwnMatchAsync(id, request, ct))
            .WithName("UpdateOwnMatch")
            .WithSummary("Cambiar un partido propio")
            .WithDescription("Solo cuentas de club. Cambia el tipo, el rival, el nombre, la fecha, el campo o el equipo; su taquilla va con él. Con la taquilla abierta, 409 own_match.box_office_open.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        own.MapDelete("/{id:guid}", async (Guid id, IAttendanceRepository attendance, CancellationToken ct) =>
            {
                await attendance.DeleteOwnMatchAsync(id, ct);
                return Results.NoContent();
            })
            .WithName("DeleteOwnMatch")
            .WithSummary("Borrar un partido propio")
            .WithDescription("Solo cuentas de club. Borra el partido y su taquilla (lo apuntado, los toques de la puerta y su enlace). Con la taquilla abierta, 409 own_match.box_office_open.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // La taquilla en directo de un partido, para la cuenta del club.
        var live = group.MapGroup("/matches/{matchId:guid}/box-office");

        live.MapGet("/", (Guid matchId, Guid? deviceId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.GetBoxOfficeAsync(new BoxOfficeKey.OfClub(matchId), deviceId, ct))
            .WithName("GetBoxOffice")
            .WithSummary("Taquilla en directo de un partido")
            .WithDescription("Solo cuentas de club, partidos en casa de sus equipos. Estado (sin abrir, abierta o cerrada), tipos de entrada con lo que lleva cada uno, personas y recaudación, lo apuntado desde el móvil deviceId, las otras puertas y el enlace de la puerta.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        live.MapGet("/stamp", (Guid matchId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.GetBoxOfficeStampAsync(new BoxOfficeKey.OfClub(matchId), ct))
            .WithName("GetBoxOfficeStamp")
            .WithSummary("Huella de la taquilla en directo")
            .WithDescription("Cambia con cualquier toque, «Deshacer» o cambio de la taquilla: los móviles la preguntan a menudo y solo piden la taquilla entera si cambia. Fuera del límite de llamadas por ruta.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        live.MapPut("/tickets", (Guid matchId, BoxOfficeTicketsRequest request, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.SetTicketTypesAsync(matchId, request, ct))
            .WithName("SetBoxOfficeTickets")
            .WithSummary("Preparar los tipos de entrada y sus precios")
            .WithDescription("Solo cuentas de club: antes de abrirla o con ella abierta (cerrada, se corrige a mano). Las vendidas no se tocan; un tipo con entradas no se puede quitar (422 attendance.ticket_in_use).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        live.MapPost("/open", (Guid matchId, BoxOfficeOpenRequest? request, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.OpenAsync(new BoxOfficeKey.OfClub(matchId), request, ct))
            .WithName("OpenBoxOffice")
            .WithSummary("Iniciar la recaudación")
            .WithDescription("Solo cuentas de club, el día del partido (hora de España) y nunca de uno aplazado o cancelado. Abre la taquilla en directo, con los tipos y precios que vengan; si se cerró antes de tiempo, la vuelve a abrir.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        live.MapPost("/entries", (Guid matchId, BoxOfficeEntriesRequest request, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.RecordEntriesAsync(new BoxOfficeKey.OfClub(matchId), request, ct))
            .WithName("RecordBoxOfficeEntries")
            .WithSummary("Apuntar los que entran")
            .WithDescription("Los toques de la puerta en orden (una persona con su tipo de entrada o sin entrada, o «Deshacer» uno). Cada toque lleva su id: un reintento no cuenta dos veces. Con la taquilla cerrada solo cuentan los hechos antes de cerrarla (se quedaron en la cola de un móvil sin cobertura); los que no se guardan vuelven en rejected. Fuera del límite de llamadas por ruta.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        live.MapPost("/close", (Guid matchId, Guid? deviceId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.CloseAsync(new BoxOfficeKey.OfClub(matchId), deviceId, ct))
            .WithName("CloseBoxOffice")
            .WithSummary("Cerrar la taquilla")
            .WithDescription("Deja el partido apuntado con lo contado, también para las otras puertas.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        live.MapPost("/door-link", (Guid matchId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.CreateDoorLinkAsync(matchId, ct))
            .WithName("CreateBoxOfficeDoorLink")
            .WithSummary("Sacar el enlace de la puerta")
            .WithDescription("Solo cuentas de club. Un enlace para quien cobre en la puerta, sin cuenta: abre la taquilla de ese partido el día del partido, apunta los que entran y la cierra. Vale hasta el día siguiente al del partido; uno nuevo deja sin valor el anterior. El código va en doorToken.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        live.MapDelete("/door-link", (Guid matchId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.RemoveDoorLinkAsync(matchId, ct))
            .WithName("RemoveBoxOfficeDoorLink")
            .WithSummary("Quitar el enlace de la puerta")
            .WithDescription("Solo cuentas de club. El enlace deja de valer al momento.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Con el enlace de la puerta, sin cuenta: solo esa taquilla. Un enlace que no vale (quitado, pasado el día siguiente al
        // partido) es un 404 attendance.door_link_invalid; sin la licencia del club, 403.
        var door = app.MapGroup("/api/box-office/{token}").WithTags("Taquilla en la puerta").AllowAnonymous();

        door.MapGet("/", (string token, Guid? deviceId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.GetBoxOfficeAsync(new BoxOfficeKey.OfDoor(token), deviceId, ct))
            .WithName("GetDoorBoxOffice")
            .WithSummary("Taquilla del enlace de la puerta")
            .WithDescription("Sin cuenta. Lo mismo que ve el club de la taquilla en directo, sin el enlace.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        door.MapGet("/stamp", (string token, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.GetBoxOfficeStampAsync(new BoxOfficeKey.OfDoor(token), ct))
            .WithName("GetDoorBoxOfficeStamp")
            .WithSummary("Huella de la taquilla del enlace de la puerta")
            .WithDescription("Sin cuenta. Fuera del límite de llamadas por ruta.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        door.MapPost("/open", (string token, Guid? deviceId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.OpenAsync(new BoxOfficeKey.OfDoor(token), new BoxOfficeOpenRequest(null, deviceId), ct))
            .WithName("OpenDoorBoxOffice")
            .WithSummary("Iniciar la recaudación desde la puerta")
            .WithDescription("Sin cuenta, el día del partido y solo la primera vez (con los tipos y precios que preparó el club). Si ya se cerró, solo la vuelve a abrir el club.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        door.MapPost("/entries", (string token, BoxOfficeEntriesRequest request, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.RecordEntriesAsync(new BoxOfficeKey.OfDoor(token), request, ct))
            .WithName("RecordDoorBoxOfficeEntries")
            .WithSummary("Apuntar los que entran desde la puerta")
            .WithDescription("Sin cuenta. Como en la taquilla del club. Fuera del límite de llamadas por ruta.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        door.MapPost("/close", (string token, Guid? deviceId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.CloseAsync(new BoxOfficeKey.OfDoor(token), deviceId, ct))
            .WithName("CloseDoorBoxOffice")
            .WithSummary("Cerrar la taquilla desde la puerta")
            .WithDescription("Sin cuenta. Se cierra también para las otras puertas; volver a abrirla es cosa del club.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
