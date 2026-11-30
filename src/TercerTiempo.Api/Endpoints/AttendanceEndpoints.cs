using TercerTiempo.Repository.Attendance;

namespace TercerTiempo.Api.Endpoints;

internal static class AttendanceEndpoints
{
    public static IEndpointRouteBuilder MapAttendanceEndpoints(this IEndpointRouteBuilder app)
    {
        // Taquilla: asistencia y entradas de los partidos de los equipos del club. Solo la cuenta de club la ve y la apunta.
        var group = app.MapGroup("/api/clubs/me/attendance").WithTags("Taquilla").RequireAuthorization();

        group.MapGet("/", (Guid? teamId, IAttendanceRepository attendance, CancellationToken ct) => attendance.GetClubAttendanceAsync(teamId, ct))
            .WithName("GetClubAttendance")
            .WithSummary("Taquilla de los partidos del club")
            .WithDescription("Solo cuentas de club. Los partidos de sus equipos (o del equipo teamId) en la temporada que se está viendo, del más reciente al más antiguo y sin los cancelados, con lo apuntado de cada uno: asistentes, entradas por tipo y precio, recaudación y notas. lastTickets son los tipos y precios de la última taquilla apuntada, para proponerlos en la siguiente.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("/matches/{matchId:guid}", (Guid matchId, MatchAttendanceRequest request, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.RecordAsync(matchId, request, ct))
            .WithName("RecordMatchAttendance")
            .WithSummary("Apuntar la taquilla de un partido")
            .WithDescription("Solo cuentas de club, para partidos de sus equipos que ya han empezado. Guarda entera la taquilla del partido (asistentes, tipos de entrada con su precio en céntimos y las vendidas, notas): las líneas que no vienen se borran.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/matches/{matchId:guid}", (Guid matchId, Guid? teamId, IAttendanceRepository attendance, CancellationToken ct) =>
                attendance.DeleteAsync(matchId, teamId, ct))
            .WithName("DeleteMatchAttendance")
            .WithSummary("Borrar la taquilla de un partido")
            .WithDescription("Solo cuentas de club. Devuelve el partido sin taquilla.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/export", async (Guid? teamId, bool? homeOnly, IAttendanceRepository attendance, CancellationToken ct) =>
            {
                var file = await attendance.ExportAsync(teamId, homeOnly ?? false, ct);
                return Results.File(file.Content, "text/csv; charset=utf-8", file.FileName);
            })
            .WithName("ExportClubAttendance")
            .WithSummary("Exportar la taquilla a CSV")
            .WithDescription("Solo cuentas de club. Hoja CSV para Excel (punto y coma, coma decimal, UTF-8 con BOM) con una fila por tipo de entrada de cada partido apuntado de la temporada que se está viendo y una fila final de totales. homeOnly=true deja solo los partidos en casa.")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }
}
