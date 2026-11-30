using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Infrastructure.Persistence;
using TercerTiempo.Infrastructure.RealData;

namespace TercerTiempo.Infrastructure.Jobs;

// /jobs enseña juntas las ejecuciones de las dos bases (las descargas, en la de datos reales; lo demás, en la del entorno),
// así que cada cambio se busca en las dos. Las de antes de existir la base real pueden estar en ambas con el mismo Id.
internal sealed class JobRunHistory(IServiceScopeFactory scopes, TimeProvider clock) : IJobRunHistory
{
    public async Task<int> ReviewAsync(IReadOnlyCollection<Guid> runIds, string? review, CancellationToken cancellationToken)
    {
        var ids = runIds.Distinct().ToList();
        DateTimeOffset? at = review is null ? null : clock.GetUtcNow();
        var updated = 0;
        foreach (var realData in new[] { false, true })
        {
            using var scope = Open(realData);
            updated += await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<JobRun>()
                .Where(r => ids.Contains(r.Id))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.ErrorsReview, review)
                    .SetProperty(r => r.ErrorsReviewedAt, at), cancellationToken);
        }
        return Math.Min(updated, ids.Count);
    }

    public async Task<JobRunRemoval> DeleteAsync(Guid runId, CancellationToken cancellationToken)
    {
        var removal = JobRunRemoval.NotFound;
        foreach (var realData in new[] { false, true })
        {
            using var scope = Open(realData);
            var runs = scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<JobRun>();
            // La que sigue en marcha la cierra su trabajo al acabar: sin la fila, su resultado no quedaría en ningún sitio.
            if (await runs.AnyAsync(r => r.Id == runId && r.Status == JobRunStatus.Running, cancellationToken))
                return JobRunRemoval.StillRunning;
            if (await runs.Where(r => r.Id == runId).ExecuteDeleteAsync(cancellationToken) > 0)
                removal = JobRunRemoval.Deleted;
        }
        return removal;
    }

    private IServiceScope Open(bool realData) => realData ? scopes.CreateRealDataScope() : scopes.CreateEnvironmentScope();
}
