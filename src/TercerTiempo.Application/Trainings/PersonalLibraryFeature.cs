using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Personal;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Trainings;

namespace TercerTiempo.Application.Trainings;

// La biblioteca propia del entrenador: sus ejercicios, no los de un club. Los lleva consigo y, cuando está en el cuerpo
// técnico de una plantilla, los copia a la de la plantilla (o se trae a la suya los de la plantilla) con un clic.

public sealed record ListMyExercisesQuery : IQuery<IReadOnlyList<ExerciseDto>>;

public sealed record CreateMyExerciseCommand(string Name, ExerciseType Type, int DurationMinutes, string? Description, string? Material) : ICommand<IReadOnlyList<ExerciseDto>>;

public sealed record UpdateMyExerciseCommand(Guid ExerciseId, string Name, ExerciseType Type, int DurationMinutes, string? Description, string? Material) : ICommand<IReadOnlyList<ExerciseDto>>;

public sealed record DeleteMyExerciseCommand(Guid ExerciseId) : ICommand<IReadOnlyList<ExerciseDto>>;

public sealed record CopyMyExercisesToSquadCommand(Guid SquadId, IReadOnlyList<Guid> ExerciseIds) : ICommand<ExercisesCopiedDto>;

public sealed record CopySquadExercisesToMineCommand(Guid SquadId, IReadOnlyList<Guid> ExerciseIds) : ICommand<ExercisesCopiedDto>;

public sealed record ExercisesCopiedDto(
    [property: Description("Ejercicios copiados.")]
    int Copied,
    [property: Description("Los que ya estaban en la biblioteca de destino (mismo nombre y tipo): no se repiten.")]
    int Skipped,
    [property: Description("La biblioteca de destino, ya con las copias.")]
    IReadOnlyList<ExerciseDto> Library);

internal static class PersonalLibrary
{
    public const int MaxCopy = 200;

    // Mismo nombre (sin mayúsculas ni espacios de más) y mismo tipo: es el mismo ejercicio y no se copia otra vez.
    public static bool SameExercise(Exercise a, Exercise b) =>
        a.Type == b.Type && string.Equals(a.Name.Trim(), b.Name.Trim(), StringComparison.OrdinalIgnoreCase);

    public static async Task<Exercise> MineAsync(IExerciseStore exercises, Guid coachId, Guid exerciseId, CancellationToken cancellationToken)
    {
        var exercise = await exercises.GetByIdAsync(exerciseId, cancellationToken);
        return exercise is not null && exercise.IsOwnedBy(coachId)
            ? exercise
            : throw new NotFoundException(ErrorCode.ExerciseNotFound, exerciseId);
    }
}

internal sealed class MyExerciseValidator : AbstractValidator<CreateMyExerciseCommand>
{
    public MyExerciseValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.DurationMinutes).InclusiveBetween(1, TrainingCatalog.MaxDurationMinutes).WithCatalogMessage(ErrorCode.ExerciseDurationRange, TrainingCatalog.MaxDurationMinutes);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.Material).MaximumLength(300);
    }
}

internal sealed class UpdateMyExerciseValidator : AbstractValidator<UpdateMyExerciseCommand>
{
    public UpdateMyExerciseValidator()
    {
        RuleFor(x => x.ExerciseId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.DurationMinutes).InclusiveBetween(1, TrainingCatalog.MaxDurationMinutes).WithCatalogMessage(ErrorCode.ExerciseDurationRange, TrainingCatalog.MaxDurationMinutes);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.Material).MaximumLength(300);
    }
}

internal sealed class CopyMyExercisesToSquadValidator : AbstractValidator<CopyMyExercisesToSquadCommand>
{
    public CopyMyExercisesToSquadValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.ExerciseIds).NotEmpty();
        RuleFor(x => x.ExerciseIds.Count).LessThanOrEqualTo(PersonalLibrary.MaxCopy).When(x => x.ExerciseIds is not null);
    }
}

internal sealed class CopySquadExercisesToMineValidator : AbstractValidator<CopySquadExercisesToMineCommand>
{
    public CopySquadExercisesToMineValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.ExerciseIds).NotEmpty();
        RuleFor(x => x.ExerciseIds.Count).LessThanOrEqualTo(PersonalLibrary.MaxCopy).When(x => x.ExerciseIds is not null);
    }
}

internal sealed class ListMyExercisesHandler(ICurrentUser currentUser, ILicenseGate gate, IExerciseStore exercises)
    : IQueryHandler<ListMyExercisesQuery, IReadOnlyList<ExerciseDto>>
{
    public async Task<IReadOnlyList<ExerciseDto>> Handle(ListMyExercisesQuery query, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        return TrainingMapper.ToList(await exercises.GetByCoachAsync(coachId, cancellationToken));
    }
}

internal sealed class CreateMyExerciseHandler(ICurrentUser currentUser, ILicenseGate gate, IExerciseStore exercises, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<CreateMyExerciseCommand, IReadOnlyList<ExerciseDto>>
{
    public async Task<IReadOnlyList<ExerciseDto>> Handle(CreateMyExerciseCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        exercises.Add(Exercise.CreatePersonal(coachId, command.Name, command.Type, command.DurationMinutes, command.Description, command.Material, clock.GetUtcNow()));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return TrainingMapper.ToList(await exercises.GetByCoachAsync(coachId, cancellationToken));
    }
}

internal sealed class UpdateMyExerciseHandler(ICurrentUser currentUser, ILicenseGate gate, IExerciseStore exercises, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<UpdateMyExerciseCommand, IReadOnlyList<ExerciseDto>>
{
    public async Task<IReadOnlyList<ExerciseDto>> Handle(UpdateMyExerciseCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var exercise = await PersonalLibrary.MineAsync(exercises, coachId, command.ExerciseId, cancellationToken);
        exercise.Update(command.Name, command.Type, command.DurationMinutes, command.Description, command.Material, clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return TrainingMapper.ToList(await exercises.GetByCoachAsync(coachId, cancellationToken));
    }
}

internal sealed class DeleteMyExerciseHandler(ICurrentUser currentUser, ILicenseGate gate, IExerciseStore exercises, IUnitOfWork unitOfWork)
    : ICommandHandler<DeleteMyExerciseCommand, IReadOnlyList<ExerciseDto>>
{
    public async Task<IReadOnlyList<ExerciseDto>> Handle(DeleteMyExerciseCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var exercise = await PersonalLibrary.MineAsync(exercises, coachId, command.ExerciseId, cancellationToken);
        await exercises.RemoveAsync(exercise, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return TrainingMapper.ToList(await exercises.GetByCoachAsync(coachId, cancellationToken));
    }
}

// De la biblioteca propia a la de una plantilla en la que está en el cuerpo técnico (y con la licencia de su equipo).
internal sealed class CopyMyExercisesToSquadHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    ISquadStore squads,
    ICoachStore coaches,
    IClubStore clubs,
    IExerciseStore exercises,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CopyMyExercisesToSquadCommand, ExercisesCopiedDto>
{
    public async Task<ExercisesCopiedDto> Handle(CopyMyExercisesToSquadCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        await gate.EnsureSquadAccessAsync(squad.Id, currentUser, cancellationToken);
        var editor = await Resolvers.CurrentEditorAsync(currentUser, coaches, clubs, cancellationToken);

        var mine = await exercises.GetByIdsAsync(command.ExerciseIds, cancellationToken);
        if (mine.Count != command.ExerciseIds.Distinct().Count() || mine.Any(e => !e.IsOwnedBy(coachId)))
            throw new NotFoundException(ErrorCode.ExerciseNotFound, command.ExerciseIds.First(id => mine.All(e => e.Id != id || !e.IsOwnedBy(coachId))));

        var library = (await exercises.GetBySquadAsync(squad.Id, cancellationToken)).ToList();
        var now = clock.GetUtcNow();
        var copied = 0;
        foreach (var exercise in mine)
        {
            if (library.Any(e => PersonalLibrary.SameExercise(e, exercise))) continue;
            var copy = exercise.CopyTo(squad, editor, now);
            exercises.Add(copy);
            library.Add(copy);
            copied++;
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new ExercisesCopiedDto(copied, mine.Count - copied, TrainingMapper.ToList(library));
    }
}

// De la biblioteca de una plantilla en la que está en el cuerpo técnico a la suya propia.
internal sealed class CopySquadExercisesToMineHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    ISquadStore squads,
    IClubStore clubs,
    IExerciseStore exercises,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CopySquadExercisesToMineCommand, ExercisesCopiedDto>
{
    public async Task<ExercisesCopiedDto> Handle(CopySquadExercisesToMineCommand command, CancellationToken cancellationToken)
    {
        var coachId = await PersonalAccess.CoachAsync(currentUser, gate, cancellationToken);
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        await gate.EnsureSquadAccessAsync(squad.Id, currentUser, cancellationToken);

        var chosen = await exercises.GetByIdsAsync(command.ExerciseIds, cancellationToken);
        if (chosen.Count != command.ExerciseIds.Distinct().Count() || chosen.Any(e => e.SquadId != squad.Id))
            throw new NotFoundException(ErrorCode.ExerciseNotFound, command.ExerciseIds.First(id => chosen.All(e => e.Id != id || e.SquadId != squad.Id)));

        var library = (await exercises.GetByCoachAsync(coachId, cancellationToken)).ToList();
        var now = clock.GetUtcNow();
        var copied = 0;
        foreach (var exercise in chosen)
        {
            if (library.Any(e => PersonalLibrary.SameExercise(e, exercise))) continue;
            var copy = exercise.CopyToPersonal(coachId, now);
            exercises.Add(copy);
            library.Add(copy);
            copied++;
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new ExercisesCopiedDto(copied, chosen.Count - copied, TrainingMapper.ToList(library));
    }
}
