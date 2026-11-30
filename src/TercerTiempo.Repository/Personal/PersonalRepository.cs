using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Personal;
using TercerTiempo.Application.Trainings;
using TercerTiempo.Domain.Follows;
using TercerTiempo.Domain.Trainings;
using TercerTiempo.Repository.Trainings;

namespace TercerTiempo.Repository.Personal;

public sealed record FollowRequest(
    [property: Description("Team (un equipo) o Player (la ficha de un jugador en la plantilla publicada de su equipo).")]
    FollowKind Kind,
    [property: Description("Con Kind = Team: el equipo.")]
    Guid? TeamId,
    [property: Description("Con Kind = Player: su ficha (el id de su fila en la ficha del equipo).")]
    Guid? RosterEntryId,
    [property: Description("Opcional: nota privada, solo la ve quien sigue.")]
    string? Note);

public sealed record FollowNoteRequest(
    [property: Description("Nota privada; vacía o null la borra.")]
    string? Note);

public sealed record ExerciseCopyRequest(
    [property: Description("Plantilla de cuyo cuerpo técnico vigente forma parte quien copia.")]
    Guid SquadId,
    [property: Description("Ejercicios que se copian (hasta 200). Los que ya están en la biblioteca de destino, con el mismo nombre y tipo, no se repiten.")]
    IReadOnlyList<Guid> ExerciseIds);

public sealed record PlannedSessionRequest(
    [property: Description("Season (entrenamiento de la semana), Preseason, Recovery, MatchPreparation u Other.")]
    TrainingKind Kind,
    [property: Description("Opcional; si falta se usa el nombre del tipo.")]
    string? Title,
    DateTimeOffset StartsAt,
    int DurationMinutes,
    string? Location,
    string? Notes,
    [property: Description("Solo al crear: ejercicios de la sesión, en orden; vacío para prepararlos después.")]
    IReadOnlyList<TrainingItemInput>? Items);

public interface IPersonalRepository
{
    Task<IReadOnlyList<FollowDto>> ListFollowsAsync(CancellationToken cancellationToken = default);
    Task<FollowTargetsDto> FollowTargetsAsync(CancellationToken cancellationToken = default);
    Task<FollowDto> FollowAsync(FollowRequest request, CancellationToken cancellationToken = default);
    Task<FollowDto> UpdateFollowNoteAsync(Guid followId, FollowNoteRequest request, CancellationToken cancellationToken = default);
    Task<bool> UnfollowAsync(Guid followId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExerciseDto>> ListMyExercisesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExerciseDto>> CreateMyExerciseAsync(ExerciseRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExerciseDto>> UpdateMyExerciseAsync(Guid exerciseId, ExerciseRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExerciseDto>> DeleteMyExerciseAsync(Guid exerciseId, CancellationToken cancellationToken = default);
    Task<ExercisesCopiedDto> CopyMyExercisesToSquadAsync(ExerciseCopyRequest request, CancellationToken cancellationToken = default);
    Task<ExercisesCopiedDto> CopySquadExercisesToMineAsync(ExerciseCopyRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlannedSessionDto>> ListPlannedSessionsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    Task<PlannedSessionDto> GetPlannedSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
    Task<PlannedSessionDto> PlanSessionAsync(PlannedSessionRequest request, CancellationToken cancellationToken = default);
    Task<PlannedSessionDto> UpdatePlannedSessionAsync(Guid sessionId, PlannedSessionRequest request, CancellationToken cancellationToken = default);
    Task<PlannedSessionDto> SetPlannedSessionItemsAsync(Guid sessionId, TrainingItemsRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeletePlannedSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
}

internal sealed class PersonalRepository(
    IQueryHandler<ListFollowsQuery, IReadOnlyList<FollowDto>> listFollows,
    IQueryHandler<GetFollowTargetsQuery, FollowTargetsDto> followTargets,
    ICommandHandler<FollowCommand, FollowDto> follow,
    ICommandHandler<UpdateFollowNoteCommand, FollowDto> updateFollowNote,
    ICommandHandler<UnfollowCommand, bool> unfollow,
    IQueryHandler<ListMyExercisesQuery, IReadOnlyList<ExerciseDto>> listMyExercises,
    ICommandHandler<CreateMyExerciseCommand, IReadOnlyList<ExerciseDto>> createMyExercise,
    ICommandHandler<UpdateMyExerciseCommand, IReadOnlyList<ExerciseDto>> updateMyExercise,
    ICommandHandler<DeleteMyExerciseCommand, IReadOnlyList<ExerciseDto>> deleteMyExercise,
    ICommandHandler<CopyMyExercisesToSquadCommand, ExercisesCopiedDto> copyToSquad,
    ICommandHandler<CopySquadExercisesToMineCommand, ExercisesCopiedDto> copyFromSquad,
    IQueryHandler<ListMyPlannedSessionsQuery, IReadOnlyList<PlannedSessionDto>> listPlanned,
    IQueryHandler<GetMyPlannedSessionQuery, PlannedSessionDto> getPlanned,
    ICommandHandler<PlanMySessionCommand, PlannedSessionDto> plan,
    ICommandHandler<UpdateMyPlannedSessionCommand, PlannedSessionDto> updatePlanned,
    ICommandHandler<SetMyPlannedSessionItemsCommand, PlannedSessionDto> setPlannedItems,
    ICommandHandler<DeleteMyPlannedSessionCommand, bool> deletePlanned) : IPersonalRepository
{
    public Task<IReadOnlyList<FollowDto>> ListFollowsAsync(CancellationToken cancellationToken = default) =>
        listFollows.Handle(new ListFollowsQuery(), cancellationToken);

    public Task<FollowTargetsDto> FollowTargetsAsync(CancellationToken cancellationToken = default) =>
        followTargets.Handle(new GetFollowTargetsQuery(), cancellationToken);

    public Task<FollowDto> FollowAsync(FollowRequest request, CancellationToken cancellationToken = default) =>
        follow.Handle(new FollowCommand(request.Kind, request.TeamId, request.RosterEntryId, request.Note), cancellationToken);

    public Task<FollowDto> UpdateFollowNoteAsync(Guid followId, FollowNoteRequest request, CancellationToken cancellationToken = default) =>
        updateFollowNote.Handle(new UpdateFollowNoteCommand(followId, request.Note), cancellationToken);

    public Task<bool> UnfollowAsync(Guid followId, CancellationToken cancellationToken = default) =>
        unfollow.Handle(new UnfollowCommand(followId), cancellationToken);

    public Task<IReadOnlyList<ExerciseDto>> ListMyExercisesAsync(CancellationToken cancellationToken = default) =>
        listMyExercises.Handle(new ListMyExercisesQuery(), cancellationToken);

    public Task<IReadOnlyList<ExerciseDto>> CreateMyExerciseAsync(ExerciseRequest request, CancellationToken cancellationToken = default) =>
        createMyExercise.Handle(new CreateMyExerciseCommand(request.Name, request.Type, request.DurationMinutes, request.Description, request.Material), cancellationToken);

    public Task<IReadOnlyList<ExerciseDto>> UpdateMyExerciseAsync(Guid exerciseId, ExerciseRequest request, CancellationToken cancellationToken = default) =>
        updateMyExercise.Handle(new UpdateMyExerciseCommand(exerciseId, request.Name, request.Type, request.DurationMinutes, request.Description, request.Material), cancellationToken);

    public Task<IReadOnlyList<ExerciseDto>> DeleteMyExerciseAsync(Guid exerciseId, CancellationToken cancellationToken = default) =>
        deleteMyExercise.Handle(new DeleteMyExerciseCommand(exerciseId), cancellationToken);

    public Task<ExercisesCopiedDto> CopyMyExercisesToSquadAsync(ExerciseCopyRequest request, CancellationToken cancellationToken = default) =>
        copyToSquad.Handle(new CopyMyExercisesToSquadCommand(request.SquadId, request.ExerciseIds ?? []), cancellationToken);

    public Task<ExercisesCopiedDto> CopySquadExercisesToMineAsync(ExerciseCopyRequest request, CancellationToken cancellationToken = default) =>
        copyFromSquad.Handle(new CopySquadExercisesToMineCommand(request.SquadId, request.ExerciseIds ?? []), cancellationToken);

    public Task<IReadOnlyList<PlannedSessionDto>> ListPlannedSessionsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        listPlanned.Handle(new ListMyPlannedSessionsQuery(from, to), cancellationToken);

    public Task<PlannedSessionDto> GetPlannedSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        getPlanned.Handle(new GetMyPlannedSessionQuery(sessionId), cancellationToken);

    public Task<PlannedSessionDto> PlanSessionAsync(PlannedSessionRequest request, CancellationToken cancellationToken = default) =>
        plan.Handle(new PlanMySessionCommand(
            request.Kind, request.Title, request.StartsAt, request.DurationMinutes, request.Location, request.Notes, request.Items ?? []), cancellationToken);

    public Task<PlannedSessionDto> UpdatePlannedSessionAsync(Guid sessionId, PlannedSessionRequest request, CancellationToken cancellationToken = default) =>
        updatePlanned.Handle(new UpdateMyPlannedSessionCommand(
            sessionId, request.Kind, request.Title, request.StartsAt, request.DurationMinutes, request.Location, request.Notes), cancellationToken);

    public Task<PlannedSessionDto> SetPlannedSessionItemsAsync(Guid sessionId, TrainingItemsRequest request, CancellationToken cancellationToken = default) =>
        setPlannedItems.Handle(new SetMyPlannedSessionItemsCommand(sessionId, request.Items ?? []), cancellationToken);

    public Task<bool> DeletePlannedSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        deletePlanned.Handle(new DeleteMyPlannedSessionCommand(sessionId), cancellationToken);
}
