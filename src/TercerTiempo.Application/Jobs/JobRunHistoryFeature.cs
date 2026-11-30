using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Jobs;

// El historial de /jobs desde la administración: los errores de una ejecución se marcan como vistos o solucionados (dejan
// de salir como pendientes, y se pueden volver a dejar pendientes) y una ejecución se puede borrar entera.
public interface IJobRunHistory
{
    // Cuántas de esas ejecuciones siguen en el historial y han quedado así; review null las deja otra vez pendientes.
    Task<int> ReviewAsync(IReadOnlyCollection<Guid> runIds, string? review, CancellationToken cancellationToken);

    Task<JobRunRemoval> DeleteAsync(Guid runId, CancellationToken cancellationToken);
}

public enum JobRunRemoval
{
    Deleted,
    NotFound,
    StillRunning,
}

public sealed record ReviewJobRunsCommand(
    [property: Description("Las ejecuciones, hasta 200.")]
    IReadOnlyList<Guid> RunIds,
    [property: Description("seen (visto), solved (solucionado) o null para dejarlas otra vez pendientes.")]
    string? Review) : ICommand<JobRunsReviewedDto>;

public sealed record JobRunsReviewedDto(int Updated);

internal sealed class ReviewJobRunsValidator : AbstractValidator<ReviewJobRunsCommand>
{
    public const int MaxRuns = 200;

    public ReviewJobRunsValidator()
    {
        RuleFor(x => x.RunIds).NotEmpty().Must(ids => ids is null || ids.Count <= MaxRuns).WithName("Ejecuciones");
        RuleFor(x => x.Review).Must(JobErrorsReview.IsKnown).WithCatalogMessage(ErrorCode.RequestInvalidParameter, "review");
    }
}

internal sealed class ReviewJobRunsHandler(IJobRunHistory history) : ICommandHandler<ReviewJobRunsCommand, JobRunsReviewedDto>
{
    public async Task<JobRunsReviewedDto> Handle(ReviewJobRunsCommand command, CancellationToken cancellationToken)
    {
        var updated = await history.ReviewAsync(command.RunIds.Distinct().ToList(), command.Review, cancellationToken);
        if (updated == 0) throw new NotFoundException(ErrorCode.JobRunNotFound);
        return new JobRunsReviewedDto(updated);
    }
}

public sealed record DeleteJobRunCommand(Guid RunId) : ICommand<bool>;

internal sealed class DeleteJobRunHandler(IJobRunHistory history) : ICommandHandler<DeleteJobRunCommand, bool>
{
    public async Task<bool> Handle(DeleteJobRunCommand command, CancellationToken cancellationToken) =>
        await history.DeleteAsync(command.RunId, cancellationToken) switch
        {
            JobRunRemoval.NotFound => throw new NotFoundException(ErrorCode.JobRunNotFound),
            JobRunRemoval.StillRunning => throw new ConflictException(ErrorCode.JobRunStillRunning),
            _ => true,
        };
}
