using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Application.Reschedules;
using TercerTiempo.Infrastructure.Jobs;

namespace TercerTiempo.Infrastructure.Alerts;

// Cambios de horario al día con el calendario de la liga (aplicados o caducados), con su aviso a los dos equipos (no llama a
// nada de fuera).
internal sealed class MatchReschedulesWorker(
    IServiceScopeFactory scopeFactory,
    JobScheduler scheduler,
    TimeProvider clock,
    ILogger<MatchReschedulesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var job = scheduler.Get(JobNames.MatchReschedules);
        if (!job.Enabled) return;
        try
        {
            var due = await scheduler.FirstDueAsync(job.Name, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var manual = await scheduler.WaitAsync(job.Name, due, stoppingToken);
                try
                {
                    await scheduler.RunAsync(job.Name, manual, RunOnceAsync, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Error poniendo al día los cambios de horario");
                }

                due = job.Interval is { } interval ? clock.GetUtcNow() + interval : null;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado ordenado.
        }
    }

    private async Task<JobOutcome> RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<RefreshReschedulesCommand, ReschedulesRefreshed>>();
        var result = await handler.Handle(new RefreshReschedulesCommand(), cancellationToken);
        if (result.Applied == 0 && result.Expired == 0)
            return new JobOutcome(result.Checked == 0 ? "Ninguna solicitud abierta" : $"{Count(result.Checked, "abierta", "abiertas")}, sin cambios", [], Quiet: true);

        var parts = new List<string>();
        if (result.Applied > 0) parts.Add(Count(result.Applied, "aplicada", "aplicadas"));
        if (result.Expired > 0) parts.Add(Count(result.Expired, "caducada", "caducadas"));
        return new JobOutcome(string.Join("; ", parts), []);
    }

    private static string Count(int n, string one, string many) => n == 1 ? $"1 solicitud {one}" : $"{n} solicitudes {many}";
}
