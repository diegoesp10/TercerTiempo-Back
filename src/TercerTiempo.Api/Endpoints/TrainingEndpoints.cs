using TercerTiempo.Hosting;
using TercerTiempo.Repository.Trainings;

namespace TercerTiempo.Api.Endpoints;

internal static class TrainingEndpoints
{
    public static IEndpointRouteBuilder MapTrainingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/trainings/catalog", (ITrainingsRepository trainings, CancellationToken ct) => trainings.CatalogAsync(ct))
            .WithTags("Entrenamientos")
            .WithName("GetTrainingCatalog")
            .WithSummary("Tipos de entrenamiento y de ejercicio, y los límites de duración y repetición")
            .WithDescription("Catálogo fijo: el frontal lo usa para los desplegables y los límites de los formularios.");

        MapSquad(app);
        MapPlayer(app);
        MapClub(app);
        return app;
    }

    private static void MapClub(IEndpointRouteBuilder app)
    {
        // La agenda de todo el club: sin la puerta de licencias de una plantilla, porque abarca todas; la licencia del club
        // la comprueba la consulta.
        app.MapGet("/api/clubs/me/agenda", (DateOnly from, DateOnly to, Guid? teamId, ITrainingsRepository trainings, CancellationToken ct) =>
                trainings.ClubAgendaAsync(from, to, teamId, ct))
            .WithTags("Entrenamientos")
            .RequireAuthorization()
            .WithName("GetClubAgenda")
            .WithSummary("Agenda de todos los equipos del club entre dos fechas (ambas incluidas)")
            .WithDescription("Solo cuentas de club con la licencia vigente (403 club_agenda.license_required sin ella). Junta la agenda de la plantilla de cada equipo del club (o solo la del equipo teamId) en la temporada que se está viendo: entrenamientos y partidos, cada uno con el equipo y la plantilla de los que es y el mismo detalle que en la agenda de la plantilla. teams dice qué equipos tiene el club y si su plantilla está abierta (sin plantilla no hay agenda). Como mucho 120 días por consulta (422 si se pasa).")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static void MapSquad(IEndpointRouteBuilder app)
    {
        // Todo lo de una plantilla pasa por la puerta de licencias del equipo. Lo ven el club, el cuerpo técnico y los
        // jugadores vinculados; lo prepara el cuerpo técnico vigente (el club, desde el 30-11-2026, solo lo consulta).
        var group = app.MapGroup("/api/squads").WithTags("Entrenamientos").RequireAuthorization().RequireLicense(LicenseScope.Squad);

        group.MapGet("/{squadId:guid}/exercises", (Guid squadId, ITrainingsRepository trainings, CancellationToken ct) => trainings.ListExercisesAsync(squadId, ct))
            .WithName("ListExercises")
            .WithSummary("Biblioteca de ejercicios de la plantilla")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{squadId:guid}/exercises", (Guid squadId, ExerciseRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.CreateExerciseAsync(squadId, request, ct))
            .WithName("CreateExercise")
            .WithSummary("Añadir un ejercicio a la biblioteca")
            .WithDescription("Club propietario o cuerpo técnico vigente. Nombre, tipo, duración de referencia, descripción y material. Los entrenamientos guardan su propia copia de cada ejercicio.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("/{squadId:guid}/exercises/{exerciseId:guid}", (Guid squadId, Guid exerciseId, ExerciseRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.UpdateExerciseAsync(squadId, exerciseId, request, ct))
            .WithName("UpdateExercise")
            .WithSummary("Cambiar un ejercicio de la biblioteca")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{squadId:guid}/exercises/{exerciseId:guid}", (Guid squadId, Guid exerciseId, ITrainingsRepository trainings, CancellationToken ct) => trainings.DeleteExerciseAsync(squadId, exerciseId, ct))
            .WithName("DeleteExercise")
            .WithSummary("Quitar un ejercicio de la biblioteca (las sesiones que lo usaban conservan su copia)")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{squadId:guid}/trainings/attendance", (Guid squadId, DateOnly? from, DateOnly? to, Guid? squadPlayerId, ITrainingsRepository trainings, CancellationToken ct) =>
                trainings.SquadAttendanceAsync(squadId, from, to, squadPlayerId, ct))
            .WithName("GetSquadTrainingAttendance")
            .WithSummary("Entrenamientos hechos por cada jugador")
            .WithDescription("Entre dos fechas (ambas incluidas; sin ellas, toda la temporada de la plantilla): cuántos entrenamientos acabados le tocaban a cada jugador, a cuántos vino y a cuántos faltó (y en cuántos avisó), su porcentaje y los minutos entrenados. Quien contaba con venir y no se marcó cuenta como que vino. El club y el cuerpo técnico ven a todos (o a uno, con squadPlayerId); un jugador solo a sí mismo.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{squadId:guid}/trainings", (Guid squadId, DateOnly from, DateOnly to, ITrainingsRepository trainings, CancellationToken ct) => trainings.ListTrainingsAsync(squadId, from, to, ct))
            .WithName("ListTrainings")
            .WithSummary("Entrenamientos entre dos fechas (ambas incluidas)")
            .WithDescription("Para el calendario: cada sesión con su tipo, hora, duración, cuántos ejercicios tiene y el recuento de asistencia. Un jugador vinculado recibe además su propia línea (mine). Como mucho 120 días por consulta (422 si se pasa).")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{squadId:guid}/trainings", (Guid squadId, TrainingRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.PlanTrainingAsync(squadId, request, ct))
            .WithName("PlanTraining")
            .WithSummary("Preparar un entrenamiento (o una serie semanal)")
            .WithDescription("Club propietario o cuerpo técnico vigente. Tipo, fecha y hora, duración (15-300 min), lugar, notas y ejercicios. Con repeatWeekdays y repeatUntil se crea una sesión por cada día elegido hasta esa fecha (máximo 60), todas con los mismos ejercicios y unidas por seriesId. Toda la plantilla queda como esperada en cada sesión y cada jugador con cuenta recibe una citación (TrainingCall) en su campanita: una sola por toda la serie.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{squadId:guid}/trainings/{sessionId:guid}", (Guid squadId, Guid sessionId, ITrainingsRepository trainings, CancellationToken ct) => trainings.GetTrainingAsync(squadId, sessionId, ct))
            .WithName("GetTraining")
            .WithSummary("Detalle de un entrenamiento: ejercicios y asistencia")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{squadId:guid}/trainings/{sessionId:guid}", (Guid squadId, Guid sessionId, TrainingRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.UpdateTrainingAsync(squadId, sessionId, request, ct))
            .WithName("UpdateTraining")
            .WithSummary("Cambiar tipo, fecha, duración, lugar o notas de un entrenamiento")
            .WithDescription("Solo esa sesión (la repetición no se cambia aquí). Los ejercicios van en PUT …/items. Si cambia el día, la hora o el lugar de una sesión que aún no ha empezado, se avisa a los jugadores con cuenta (TrainingCall).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{squadId:guid}/trainings/{sessionId:guid}/items", (Guid squadId, Guid sessionId, TrainingItemsRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.SetTrainingItemsAsync(squadId, sessionId, request, ct))
            .WithName("SetTrainingItems")
            .WithSummary("Guardar los ejercicios de un entrenamiento, en orden")
            .WithDescription("Sustituye la lista entera (hasta 40). Cada ejercicio lleva nombre, tipo y duración; exerciseId enlaza con la biblioteca si salió de ella.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{squadId:guid}/trainings/{sessionId:guid}/attendance", (Guid squadId, Guid sessionId, AttendanceRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.SetAttendanceAsync(squadId, sessionId, request, ct))
            .WithName("SetTrainingAttendance")
            .WithSummary("Marcar quién viene, quién va a faltar, quién vino y quién faltó")
            .WithDescription("Club propietario o cuerpo técnico vigente. Solo las líneas enviadas cambian; el resto se queda como estaba. Cada línea es de un jugador de la plantilla (squadPlayerId) o de un jugador de prueba apuntado a la sesión (trialPlayerId). Motivo opcional en WillMiss y Missed.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{squadId:guid}/trainings/{sessionId:guid}", (Guid squadId, Guid sessionId, ITrainingsRepository trainings, CancellationToken ct) => trainings.DeleteTrainingAsync(squadId, sessionId, ct))
            .WithName("DeleteTraining")
            .WithSummary("Borrar un entrenamiento")
            .WithDescription("De una en una (no hay borrado en bloque) y solo si aún no ha acabado: un entrenamiento acabado no se borra (422, training.past_locked). Si la sesión aún no ha empezado, se avisa a los jugadores con cuenta de que se anula (TrainingCall).")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{squadId:guid}/trainings/{sessionId:guid}/trial-players", (Guid squadId, Guid sessionId, TrainingTrialPlayerRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.AddTrialPlayerToTrainingAsync(squadId, sessionId, request, ct))
            .WithName("AddTrialPlayerToTraining")
            .WithSummary("Apuntar a un jugador de prueba a un entrenamiento")
            .WithDescription("Club propietario o cuerpo técnico vigente. Alguien sin ficha que viene a probar: uno ya conocido (trialPlayerId) o uno nuevo por su nombre (fullName; si ya hay uno a prueba con ese nombre se reutiliza). Entra en la lista de asistencia de esa sesión.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapDelete("/{squadId:guid}/trainings/{sessionId:guid}/trial-players/{trialPlayerId:guid}", (Guid squadId, Guid sessionId, Guid trialPlayerId, ITrainingsRepository trainings, CancellationToken ct) => trainings.RemoveTrialPlayerFromTrainingAsync(squadId, sessionId, trialPlayerId, ct))
            .WithName("RemoveTrialPlayerFromTraining")
            .WithSummary("Quitar a un jugador de prueba de un entrenamiento")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{squadId:guid}/trial-players", (Guid squadId, ITrainingsRepository trainings, CancellationToken ct) => trainings.ListTrialPlayersAsync(squadId, ct))
            .WithName("ListTrialPlayers")
            .WithSummary("Jugadores a prueba de la plantilla")
            .WithDescription("Con cuántos entrenamientos llevan y a cuántos vinieron; los que ya tienen ficha salen con promotedSquadPlayerId.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{squadId:guid}/trial-players", (Guid squadId, TrialPlayerRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.CreateTrialPlayerAsync(squadId, request, ct))
            .WithName("CreateTrialPlayer")
            .WithSummary("Apuntar a alguien que viene a prueba")
            .WithDescription("Club propietario o cuerpo técnico vigente. Solo el nombre y unas notas: sin ficha ni cuenta. Después se le apunta a los entrenamientos a los que venga.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{squadId:guid}/trial-players/{trialPlayerId:guid}", (Guid squadId, Guid trialPlayerId, TrialPlayerRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.UpdateTrialPlayerAsync(squadId, trialPlayerId, request, ct))
            .WithName("UpdateTrialPlayer")
            .WithSummary("Cambiar el nombre o las notas de un jugador de prueba")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{squadId:guid}/trial-players/{trialPlayerId:guid}", (Guid squadId, Guid trialPlayerId, ITrainingsRepository trainings, CancellationToken ct) => trainings.DeleteTrialPlayerAsync(squadId, trialPlayerId, ct))
            .WithName("DeleteTrialPlayer")
            .WithSummary("Borrar a un jugador de prueba (y sus asistencias)")
            .WithDescription("No se puede borrar al que ya tiene ficha: su historial es ya del jugador de la plantilla.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{squadId:guid}/trial-players/{trialPlayerId:guid}/promote", (Guid squadId, Guid trialPlayerId, PromoteTrialPlayerRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.PromoteTrialPlayerAsync(squadId, trialPlayerId, request, ct))
            .WithName("PromoteTrialPlayer")
            .WithSummary("Hacerle ficha: pasa a jugador de la plantilla")
            .WithDescription("Club propietario o cuerpo técnico vigente. Se da de alta en la plantilla con su nombre (posición y dorsal opcionales) y sus asistencias de prueba pasan a su ficha. Devuelve la ficha nueva.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{squadId:guid}/agenda", (Guid squadId, DateOnly from, DateOnly to, ITrainingsRepository trainings, CancellationToken ct) => trainings.AgendaAsync(squadId, from, to, ct))
            .WithName("GetSquadAgenda")
            .WithSummary("Agenda de la plantilla entre dos fechas (ambas incluidas): entrenamientos y partidos")
            .WithDescription("Para el calendario. Cada elemento dice su tipo: Training (citación a un entrenamiento, con el resumen de la sesión) o Match (partido, con el estado de su convocatoria). done indica si ya se ha realizado. Los partidos cancelados no salen; los borradores de convocatoria solo los ve quien los prepara. Como mucho 120 días por consulta (422 si se pasa).")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{squadId:guid}/grounds", (Guid squadId, ITrainingsRepository trainings, CancellationToken ct) => trainings.GroundsAsync(squadId, ct))
            .WithName("GetSquadGrounds")
            .WithSummary("Campos de fútbol de la liga de la plantilla")
            .WithDescription("Los campos de los partidos de la temporada (información pública del proveedor de datos), con su dirección y su punto en el mapa cuando se han encontrado en OpenStreetMap, y los equipos que juegan en cada uno como locales. El de casa va el primero (homeGroundId). Para elegir dónde se cita a los convocados.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{squadId:guid}/callups", (Guid squadId, ITrainingsRepository trainings, CancellationToken ct) => trainings.ListCallUpsAsync(squadId, ct))
            .WithName("ListSquadCallUps")
            .WithSummary("Estado de las convocatorias de la plantilla, por partido")
            .WithDescription("Para la lista de partidos: borrador o publicada, recuento de convocados y de respuestas y, para un jugador, su línea.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{squadId:guid}/matches/{matchId:guid}/callup", (Guid squadId, Guid matchId, ITrainingsRepository trainings, CancellationToken ct) => trainings.GetCallUpAsync(squadId, matchId, ct))
            .WithName("GetMatchCallUp")
            .WithSummary("Convocatoria de un partido")
            .WithDescription("Toda la plantilla con quién va y qué ha contestado cada uno. El borrador solo lo ve el cuerpo técnico; los jugadores la ven publicada.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{squadId:guid}/matches/{matchId:guid}/callup", (Guid squadId, Guid matchId, CallUpRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.SaveCallUpAsync(squadId, matchId, request, ct))
            .WithName("SaveMatchCallUp")
            .WithSummary("Guardar o enviar (publicar) la convocatoria de un partido")
            .WithDescription("Club propietario o cuerpo técnico vigente, solo antes del partido. Quién va, cita (hora y lugar: un campo de la liga, meetGroundId, u otro sitio escrito a mano, meetPlace) y notas. Al publicar se avisa en la app a cada jugador con cuenta, vaya o no; después, solo a quien le cambie la convocatoria. El convocado la firma; el que no va se da por enterado.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{squadId:guid}/matches/{matchId:guid}/callup/stamp", (Guid squadId, Guid matchId, ITrainingsRepository trainings, CancellationToken ct) => trainings.GetCallUpStampAsync(squadId, matchId, ct))
            .WithName("GetMatchCallUpStamp")
            .WithSummary("Huella de la convocatoria de un partido, para seguirla en directo")
            .WithDescription("Muy ligera: solo dice si ha cambiado algo de lo que se ve (alguien firma o la abre, el cuerpo técnico cambia a quién lleva o la cita, empieza el partido). Si no coincide con el stamp de la convocatoria que se tiene, se vuelve a pedir entera. Un borrador da la misma huella que no tener convocatoria. Mismos permisos que la convocatoria.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        MapCallUpResend(group);
    }

    private static void MapCallUpResend(RouteGroupBuilder group) =>
        group.MapPost("/{squadId:guid}/matches/{matchId:guid}/callup/resend", (Guid squadId, Guid matchId, ITrainingsRepository trainings, CancellationToken ct) => trainings.ResendCallUpAsync(squadId, matchId, ct))
            .WithName("ResendMatchCallUp")
            .WithSummary("Volver a enviar la convocatoria a quien no la ha abierto")
            .WithDescription("Club propietario o cuerpo técnico vigente, con la convocatoria enviada y antes del partido. Cada jugador con cuenta que aún no la ha visto recibe otro aviso (el anterior se da por resuelto). En cada línea, sentAt es el check de enviada y seenAt el doble check de vista.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static void MapPlayer(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/players/me").WithTags("Entrenamientos").RequireAuthorization().RequireLicense(LicenseScope.Player);

        group.MapGet("/trainings", (ITrainingsRepository trainings, CancellationToken ct) => trainings.MyTrainingsAsync(ct))
            .WithName("ListMyTrainings")
            .WithSummary("Próximos entrenamientos del jugador, con su asistencia")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/trainings/attendance", (Guid? squadId, DateOnly? from, DateOnly? to, ITrainingsRepository trainings, CancellationToken ct) =>
                trainings.MyAttendanceAsync(squadId, from, to, ct))
            .WithName("GetMyTrainingAttendance")
            .WithSummary("Entrenamientos hechos por el jugador")
            .WithDescription("De una temporada (squadId, de la lista seasons que devuelve) o de todas, y entre dos fechas si se dan: a cuántos entrenamientos acabados le tocaba ir, a cuántos vino, a cuántos faltó, su porcentaje y los minutos entrenados.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/trainings/{sessionId:guid}/absence", (Guid sessionId, AbsenceRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.ReportAbsenceAsync(sessionId, request, ct))
            .WithName("ReportTrainingAbsence")
            .WithSummary("Avisar de que no va a un entrenamiento (o de que al final sí)")
            .WithDescription("Solo antes de que empiece. El cuerpo técnico y el club reciben el aviso en su campanita.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/callups", (ITrainingsRepository trainings, CancellationToken ct) => trainings.MyCallUpsAsync(ct))
            .WithName("ListMyCallUps")
            .WithSummary("Convocatorias publicadas de mi equipo, con mi respuesta")
            .WithDescription("Las de los partidos que quedan y las de la última semana.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("/callups/{callUpId:guid}/seen", (Guid callUpId, ITrainingsRepository trainings, CancellationToken ct) => trainings.MarkCallUpSeenAsync(callUpId, ct))
            .WithName("MarkCallUpSeen")
            .WithSummary("Marcar la convocatoria como vista")
            .WithDescription("La llama la app al abrir la convocatoria: el cuerpo técnico ve el doble check. Solo cuenta la primera vez; firmarla también la da por vista.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPut("/callups/{callUpId:guid}/response", (Guid callUpId, CallUpResponseRequest request, ITrainingsRepository trainings, CancellationToken ct) => trainings.RespondCallUpAsync(callUpId, request, ct))
            .WithName("RespondCallUp")
            .WithSummary("Firmar la convocatoria")
            .WithDescription("Convocado: Confirmed (firmo que voy). No convocado: Acknowledged (enterado). Hasta que empiece el partido. No hay avisos de «no puedo» para los partidos: eso se habla con el cuerpo técnico, que es quien emite la convocatoria.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }
}
