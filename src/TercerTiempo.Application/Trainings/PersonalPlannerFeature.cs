using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Personal;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Trainings;

namespace TercerTiempo.Application.Trainings;

// La planificación propia del entrenador: sesiones con sus ejercicios en su calendario, sin plantilla, sin jugadores y
// sin asistencia. Es su cuaderno: una sesión de otra cuenta no existe para quien pregunta.

public sealed record PlannedSessionDto(
    Guid Id,
    TrainingKind Kind,
    string KindLabel,
    string Title,
    DateTimeOffset StartsAt,
    [property: Description("Con ejercicios, lo que suman.")]
    int DurationMinutes,
    string? Location,
    string? Notes,
    IReadOnlyList<TrainingItemDto> Items,
    DateTimeOffset UpdatedAt);

public sealed record ListMyPlannedSessionsQuery(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<PlannedSessionDto>>;

public sealed record GetMyPlannedSessionQuery(Guid SessionId) : IQuery<PlannedSessionDto>;

public sealed record PlanMySessionCommand(
    TrainingKind Kind,
    string? Title,
    DateTimeOffset StartsAt,
    int DurationMinutes,
    string? Location,
    string? Notes,
    IReadOnlyList<TrainingItemInput> Items) : ICommand<PlannedSessionDto>;

public sealed record UpdateMyPlannedSessionCommand(
    Guid SessionId, TrainingKind Kind, string? Title, DateTimeOffset StartsAt, int DurationMinutes, string? Location, string? Notes)
    : ICommand<PlannedSessionDto>;

public sealed record SetMyPlannedSessionItemsCommand(Guid SessionId, IReadOnlyList<TrainingItemInput> Items) : ICommand<PlannedSessionDto>;

public sealed record DeleteMyPlannedSessionCommand(Guid SessionId) : ICommand<bool>;

internal sealed class PlanMySessionValidator : AbstractValidator<PlanMySessionCommand>
{
    public PlanMySessionValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Title).MaximumLength(120);
        RuleFor(x => x.DurationMinutes).InclusiveBetween(TrainingCatalog.MinDurationMinutes, TrainingCatalog.MaxDurationMinutes)
            .WithCatalogMessage(ErrorCode.TrainingDurationRange, TrainingCatalog.MinDurationMinutes, TrainingCatalog.MaxDurationMinutes);
        RuleFor(x => x.Location).MaximumLength(150);
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.Items).NotNull();
        RuleFor(x => x.Items.Count).LessThanOrEqualTo(TrainingCatalog.MaxItems).When(x => x.Items is not null)
            .WithCatalogMessage(ErrorCode.TrainingItemsTooMany, TrainingCatalog.MaxItems);
        RuleForEach(x => x.Items).SetValidator(new TrainingItemInputValidator());
    }
}

internal sealed class UpdateMyPlannedSessionValidator : AbstractValidator<UpdateMyPlannedSessionCommand>
{
    public UpdateMyPlannedSessionValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Title).MaximumLength(120);
        RuleFor(x => x.DurationMinutes).InclusiveBetween(TrainingCatalog.MinDurationMinutes, TrainingCatalog.MaxDurationMinutes)
            .WithCatalogMessage(ErrorCode.TrainingDurationRange, TrainingCatalog.MinDurationMinutes, TrainingCatalog.MaxDurationMinutes);
        RuleFor(x => x.Location).MaximumLength(150);
        RuleFor(x => x.Notes).MaximumLength(2000);
    }
}

internal sealed class SetMyPlannedSessionItemsValidator : AbstractValidator<SetMyPlannedSessionItemsCommand>
{
    public SetMyPlannedSessionItemsValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
        RuleFor(x => x.Items).NotNull();
        RuleFor(x => x.Items.Count).LessThanOrEqualTo(TrainingCatalog.MaxItems).When(x => x.Items is not null)
            .WithCatalogMessage(ErrorCode.TrainingItemsTooMany, TrainingCatalog.MaxItems);
        RuleForEach(x => x.Items).SetValidator(new TrainingItemInputValidator());
    }
}

internal static class PersonalPlanner
{
    public static async Task<PlannedSession> MineAsync(IPlannedSessionStore sessions, Guid coachId, Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await sessions.GetByIdAsync(sessionId, cancellationToken);
        return session is not null && session.IsOwnedBy(coachId)
            ? session
            : throw new NotFoundException(ErrorCode.PlannedSessionNotFound, sessionId);
    }

    // El enlace a la biblioteca solo vale para ejercicios de su biblioteca propia: el id de cualquier otro se descarta y
    // el ejercicio se queda como copia suelta, igual que en los entrenamientos de una plantilla.
    public static async Task<IReadOnlyList<TrainingItemDraft>> DraftsAsync(
        IReadOnlyList<TrainingItemInput> items, Guid coachId, IExerciseStore exercises, CancellationToken cancellationToken)
    {
        var own = items.Any(i => i.ExerciseId is not null)
            ? (await exercises.GetByCoachAsync(coachId, cancellationToken)).Select(e => e.Id).ToHashSet()
            : [];
        return items
            .Select(i => new TrainingItemDraft(i.ExerciseId is { } id && own.Contains(id) ? id : null, i.Name, i.Type, i.DurationMinutes, i.Notes, TrainingGroups.From(i.Positions)))
            .ToList();
    }

    public static PlannedSessionDto ToDto(PlannedSession session) => new(
        session.Id,
        session.Kind,
        TrainingCatalog.Info(session.Kind).Label,
        session.Title,
        session.StartsAt,
        session.DurationMinutes,
        session.Location,
        session.Notes,
        session.Items
            .OrderBy(i => i.Order)
            .Select(i => new TrainingItemDto(
                i.Id, i.Order, i.ExerciseId, i.Name, i.Type, TrainingCatalog.Info(i.Type).Label, i.DurationMinutes, i.Notes, TrainingGroups.Positions(i.Groups)))
            .ToList(),
        session.UpdatedAt);
}

internal sealed class ListMyPlannedSessionsHandler(ICurrentUser currentUser, ILicenseGate gate, IPlannedSessionStore sessions)
    : IQueryHandler<ListMyPlannedSessionsQuery, IReadOnlyList<PlannedSessionDto>>
{
    public async Task<IReadOnlyList<PlannedSessionDto>> Handle(ListMyPlannedSessionsQuery query, CancellationToken cancellationToken)
    {
        TrainingClock.EnsureRange(query.From, query.To);
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var zone = TrainingClock.Zone;
        var fromDate = query.From.ToDateTime(TimeOnly.MinValue);
        var toDate = query.To.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var from = new DateTimeOffset(fromDate, zone.GetUtcOffset(fromDate));
        var to = new DateTimeOffset(toDate, zone.GetUtcOffset(toDate));
        return (await sessions.GetByCoachAsync(coachId, from, to, cancellationToken)).Select(PersonalPlanner.ToDto).ToList();
    }
}

internal sealed class GetMyPlannedSessionHandler(ICurrentUser currentUser, ILicenseGate gate, IPlannedSessionStore sessions)
    : IQueryHandler<GetMyPlannedSessionQuery, PlannedSessionDto>
{
    public async Task<PlannedSessionDto> Handle(GetMyPlannedSessionQuery query, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        return PersonalPlanner.ToDto(await PersonalPlanner.MineAsync(sessions, coachId, query.SessionId, cancellationToken));
    }
}

internal sealed class PlanMySessionHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    IPlannedSessionStore sessions,
    IExerciseStore exercises,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<PlanMySessionCommand, PlannedSessionDto>
{
    public async Task<PlannedSessionDto> Handle(PlanMySessionCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var drafts = await PersonalPlanner.DraftsAsync(command.Items, coachId, exercises, cancellationToken);
        var session = PlannedSession.Plan(
            coachId, command.Kind, command.Title, command.StartsAt, command.DurationMinutes, command.Location, command.Notes, drafts, clock.GetUtcNow());
        sessions.Add(session);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PersonalPlanner.ToDto(session);
    }
}

internal sealed class UpdateMyPlannedSessionHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    IPlannedSessionStore sessions,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<UpdateMyPlannedSessionCommand, PlannedSessionDto>
{
    public async Task<PlannedSessionDto> Handle(UpdateMyPlannedSessionCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var session = await PersonalPlanner.MineAsync(sessions, coachId, command.SessionId, cancellationToken);
        session.Update(command.Kind, command.Title, command.StartsAt, command.DurationMinutes, command.Location, command.Notes, clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PersonalPlanner.ToDto(session);
    }
}

internal sealed class SetMyPlannedSessionItemsHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    IPlannedSessionStore sessions,
    IExerciseStore exercises,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<SetMyPlannedSessionItemsCommand, PlannedSessionDto>
{
    public async Task<PlannedSessionDto> Handle(SetMyPlannedSessionItemsCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var session = await PersonalPlanner.MineAsync(sessions, coachId, command.SessionId, cancellationToken);
        session.ReplaceItems(await PersonalPlanner.DraftsAsync(command.Items, coachId, exercises, cancellationToken), clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PersonalPlanner.ToDto(session);
    }
}

internal sealed class DeleteMyPlannedSessionHandler(ICurrentUser currentUser, ILicenseGate gate, IPlannedSessionStore sessions, IUnitOfWork unitOfWork)
    : ICommandHandler<DeleteMyPlannedSessionCommand, bool>
{
    public async Task<bool> Handle(DeleteMyPlannedSessionCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var session = await PersonalPlanner.MineAsync(sessions, coachId, command.SessionId, cancellationToken);
        sessions.Remove(session);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
