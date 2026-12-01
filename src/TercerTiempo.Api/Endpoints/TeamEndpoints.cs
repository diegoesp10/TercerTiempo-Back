using TercerTiempo.Repository.Teams;

namespace TercerTiempo.Api.Endpoints;

internal static class TeamEndpoints
{
    public static IEndpointRouteBuilder MapTeamEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/teams").WithTags("Equipos");

        group.MapGet("/", (Guid competitionId, ITeamsRepository teams, CancellationToken ct) => teams.ListAsync(competitionId, ct))
            .WithName("ListTeams")
            .WithSummary("Equipos de una competición")
            .WithDescription("Equipos de la temporada en curso de la competición indicada (competitionId, de GET /api/competitions), ordenados por clasificación. Público.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{teamId:guid}", (Guid teamId, ITeamsRepository teams, CancellationToken ct) => teams.GetAsync(teamId, ct))
            .WithName("GetTeam")
            .WithSummary("Ficha del equipo")
            .WithDescription("Competición y temporada, clasificación, plantilla según el proveedor (roster, con el id que se usa para reclamar la ficha; rosterPublished indica si el proveedor la publica) y jugadores registrados en la plataforma. Público.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{teamId:guid}/crest", async (Guid teamId, int? size, HttpContext context, ITeamsRepository teams, CancellationToken ct) =>
            {
                var crest = await teams.OpenCrestAsync(teamId, size, ct);
                if (crest is null) return Results.NotFound();

                ImageCache.SetPublic(context);
                return Results.Stream(crest.Content, crest.ContentType);
            })
            .WithName("GetTeamCrest")
            .WithSummary("Escudo del equipo")
            .WithDescription("Escudo descargado de la federación y guardado en la plataforma (crestUrl de las respuestas apunta aquí cuando existe). Con size (en px), una miniatura en PNG cuyo lado mayor es 64, 128 o 192 (lo pedido sube al siguiente; por encima de 192, el original); nunca se agranda, sale sin el fondo blanco pintado alrededor del escudo (si casi todo el borde de la imagen es blanco, ese blanco se vuelve transparente) y los SVG y WebP se sirven tal cual. Con ?v= (la versión que trae crestUrl) se puede guardar un año; r= es la revisión de las miniaturas, que cambia la URL cuando cambia cómo se hacen. 404 si el equipo no tiene escudo guardado. Público.")
            .Produces(StatusCodes.Status200OK, contentType: "image/png")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{teamId:guid}/roster/{entryId:guid}/photo", async (Guid teamId, Guid entryId, HttpContext context, ITeamsRepository teams, CancellationToken ct) =>
            {
                var photo = await teams.OpenRosterPhotoAsync(teamId, entryId, ct);
                if (photo is null) return Results.NotFound();

                context.Response.Headers.CacheControl = "private, max-age=86400";
                return Results.Stream(photo.Content, photo.ContentType);
            })
            .WithName("GetRosterPhoto")
            .WithSummary("Foto de un jugador de la plantilla")
            .WithDescription("Foto subida por el club (photoUrl de las fichas apunta aquí cuando existe). Solo con sesión: el club del equipo, su cuerpo técnico y sus jugadores, y el administrador; a los demás, 404 como si no hubiera foto.")
            .Produces(StatusCodes.Status200OK, contentType: "image/jpeg")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{teamId:guid}/matches", (Guid teamId, ITeamsRepository teams, CancellationToken ct) => teams.GetMatchesAsync(teamId, ct))
            .WithName("ListTeamMatches")
            .WithSummary("Calendario y resultados del equipo")
            .WithDescription("Todos los partidos de la temporada en curso ordenados por jornada. Si se envía token, myPerformanceId indica en cuáles ya has registrado rendimiento. Público.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{teamId:guid}/roster/{entryId:guid}", (Guid teamId, Guid entryId, ITeamsRepository teams, CancellationToken ct) => teams.GetPlayerCardAsync(teamId, entryId, ct))
            .RequireAuthorization()
            .WithName("GetPlayerCard")
            .WithSummary("Ficha de un jugador")
            .WithDescription("Para cualquier cuenta con sesión (club, técnico o jugador). Datos de la ficha, equipo y temporada, y sus partidos según las actas oficiales. El perfil completo (actas de Tercer Tiempo de su cuerpo técnico, con asistencias de gol y nota) solo llega a su club y su plantilla o, si el jugador lo ha hecho público desde su cuenta, a todos (sin las observaciones del técnico).")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
