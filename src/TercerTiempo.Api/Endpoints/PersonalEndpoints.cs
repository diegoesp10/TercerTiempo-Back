using TercerTiempo.Repository.Personal;
using TercerTiempo.Repository.Trainings;

namespace TercerTiempo.Api.Endpoints;

// Las herramientas propias de las cuentas de jugador y de entrenador, tengan club o no: el seguimiento de equipos y
// jugadores y, el entrenador, su biblioteca de ejercicios y su planificación. Piden la licencia de la cuenta (la de su
// club o la individual) y solo tocan lo de quien pregunta: lo de otra cuenta responde 404.
internal static class PersonalEndpoints
{
    public static IEndpointRouteBuilder MapPersonalEndpoints(this IEndpointRouteBuilder app)
    {
        MapFollows(app);
        MapLibrary(app);
        MapPlanner(app);
        return app;
    }

    private static void MapFollows(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/follows").WithTags("Seguimiento").RequireAuthorization();

        group.MapGet("", (IPersonalRepository personal, CancellationToken ct) => personal.ListFollowsAsync(ct))
            .WithName("ListFollows")
            .WithSummary("Equipos y jugadores que sigo")
            .WithDescription("Cuentas de jugador y de entrenador con licencia (la de su club o la individual). Cada equipo con su liga, su puesto, su próximo partido y su último resultado en la temporada que se está viendo; cada jugador con los números de su temporada según las actas oficiales. Lo mismo que enseña la ficha pública del equipo, más la nota privada de quien sigue.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/targets", (IPersonalRepository personal, CancellationToken ct) => personal.FollowTargetsAsync(ct))
            .WithName("GetFollowTargets")
            .WithSummary("Qué sigo y si puedo seguir")
            .WithDescription("Para los botones «Seguir» de las fichas: cualquier cuenta con sesión; a la que no puede seguir (club, administrador o sin licencia) se le contesta canFollow = false.");

        group.MapPost("", (FollowRequest request, IPersonalRepository personal, CancellationToken ct) => personal.FollowAsync(request, ct))
            .WithName("Follow")
            .WithSummary("Seguir a un equipo o a un jugador")
            .WithDescription("Si ya se seguía, se queda como estaba. Hasta 100 a la vez (409, follow.limit). Un jugador se sigue por su ficha en la plantilla publicada de su equipo; la de un jugador que su club ha retirado no existe (404).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{followId:guid}/note", (Guid followId, FollowNoteRequest request, IPersonalRepository personal, CancellationToken ct) => personal.UpdateFollowNoteAsync(followId, request, ct))
            .WithName("UpdateFollowNote")
            .WithSummary("Cambiar mi nota de un seguimiento")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{followId:guid}", (Guid followId, IPersonalRepository personal, CancellationToken ct) => personal.UnfollowAsync(followId, ct))
            .WithName("Unfollow")
            .WithSummary("Dejar de seguir")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapLibrary(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/coaches/me/exercises").WithTags("Biblioteca propia").RequireAuthorization();

        group.MapGet("", (IPersonalRepository personal, CancellationToken ct) => personal.ListMyExercisesAsync(ct))
            .WithName("ListMyExercises")
            .WithSummary("Mi biblioteca de ejercicios")
            .WithDescription("La del entrenador, no la de un club: la lleva consigo tenga plantilla o no. Pide la licencia de su club o la individual.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("", (ExerciseRequest request, IPersonalRepository personal, CancellationToken ct) => personal.CreateMyExerciseAsync(request, ct))
            .WithName("CreateMyExercise")
            .WithSummary("Añadir un ejercicio a mi biblioteca")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("/{exerciseId:guid}", (Guid exerciseId, ExerciseRequest request, IPersonalRepository personal, CancellationToken ct) => personal.UpdateMyExerciseAsync(exerciseId, request, ct))
            .WithName("UpdateMyExercise")
            .WithSummary("Cambiar un ejercicio de mi biblioteca")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{exerciseId:guid}", (Guid exerciseId, IPersonalRepository personal, CancellationToken ct) => personal.DeleteMyExerciseAsync(exerciseId, ct))
            .WithName("DeleteMyExercise")
            .WithSummary("Quitar un ejercicio de mi biblioteca (las sesiones que lo usaban conservan su copia)")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/copy-to-squad", (ExerciseCopyRequest request, IPersonalRepository personal, CancellationToken ct) => personal.CopyMyExercisesToSquadAsync(request, ct))
            .WithName("CopyMyExercisesToSquad")
            .WithSummary("Copiar ejercicios de mi biblioteca a la de una plantilla")
            .WithDescription("Solo a una plantilla de cuyo cuerpo técnico vigente forma parte y con la licencia de su equipo. Los que ya están (mismo nombre y tipo) no se repiten. Devuelve la biblioteca de la plantilla.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/copy-from-squad", (ExerciseCopyRequest request, IPersonalRepository personal, CancellationToken ct) => personal.CopySquadExercisesToMineAsync(request, ct))
            .WithName("CopySquadExercisesToMine")
            .WithSummary("Traer ejercicios de la biblioteca de una plantilla a la mía")
            .WithDescription("Solo de una plantilla de cuyo cuerpo técnico vigente forma parte. Los que ya están (mismo nombre y tipo) no se repiten. Devuelve mi biblioteca.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapPlanner(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/coaches/me/planner").WithTags("Planificación propia").RequireAuthorization();

        group.MapGet("", (DateOnly from, DateOnly to, IPersonalRepository personal, CancellationToken ct) => personal.ListPlannedSessionsAsync(from, to, ct))
            .WithName("ListPlannedSessions")
            .WithSummary("Mis sesiones planificadas entre dos fechas")
            .WithDescription("Ambas fechas incluidas, como mucho 120 días. Sesiones del entrenador con sus ejercicios, sin plantilla, sin jugadores y sin asistencia.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{sessionId:guid}", (Guid sessionId, IPersonalRepository personal, CancellationToken ct) => personal.GetPlannedSessionAsync(sessionId, ct))
            .WithName("GetPlannedSession")
            .WithSummary("Una sesión planificada")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("", (PlannedSessionRequest request, IPersonalRepository personal, CancellationToken ct) => personal.PlanSessionAsync(request, ct))
            .WithName("PlanSession")
            .WithSummary("Planificar una sesión")
            .WithDescription("Con ejercicios, la sesión dura lo que suman. Un ejercicio solo queda enlazado a la biblioteca si es de la propia; si no, se guarda como copia suelta.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("/{sessionId:guid}", (Guid sessionId, PlannedSessionRequest request, IPersonalRepository personal, CancellationToken ct) => personal.UpdatePlannedSessionAsync(sessionId, request, ct))
            .WithName("UpdatePlannedSession")
            .WithSummary("Cambiar una sesión planificada")
            .WithDescription("Se puede cambiar también después de la fecha: es el cuaderno del entrenador. Los ejercicios van aparte (PUT /items).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{sessionId:guid}/items", (Guid sessionId, TrainingItemsRequest request, IPersonalRepository personal, CancellationToken ct) => personal.SetPlannedSessionItemsAsync(sessionId, request, ct))
            .WithName("SetPlannedSessionItems")
            .WithSummary("Cambiar los ejercicios de una sesión planificada")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{sessionId:guid}", (Guid sessionId, IPersonalRepository personal, CancellationToken ct) => personal.DeletePlannedSessionAsync(sessionId, ct))
            .WithName("DeletePlannedSession")
            .WithSummary("Borrar una sesión planificada")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}
