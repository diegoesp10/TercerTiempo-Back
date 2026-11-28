using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Application.Passes;
using TercerTiempo.Infrastructure.Jobs;

namespace TercerTiempo.Infrastructure.Passes;

// Cobros de los clubes: da por recibidos los que ya han llegado al banco, devuelve al saldo los rechazados, reintenta los
// que se quedaron sin pedir y manda solo el saldo que lleva demasiado tiempo sin cobrarse.
internal sealed class PassPayoutsWorker(
    IServiceScopeFactory scopeFactory,
    JobScheduler scheduler,
    TimeProvider clock,
    ILogger<PassPayoutsWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var job = scheduler.Get(JobNames.PassPayouts);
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
                    logger.LogError(ex, "Error revisando los cobros de los clubes");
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
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<SettlePayoutsCommand, PayoutsSettled>>();
        var result = await handler.Handle(new SettlePayoutsCommand(), cancellationToken);
        if (result is { Sent: 0, Paid: 0, Failed: 0, Automatic: 0, AccountsUpdated: 0 })
            return new JobOutcome("Ningún cobro que revisar", [], Quiet: true);

        var parts = new List<string>();
        if (result.Paid > 0) parts.Add(result.Paid == 1 ? "1 cobro llegado al banco" : $"{result.Paid} cobros llegados al banco");
        if (result.Sent > 0) parts.Add(result.Sent == 1 ? "1 cobro reintentado" : $"{result.Sent} cobros reintentados");
        if (result.Automatic > 0) parts.Add(result.Automatic == 1 ? "1 cobro automático" : $"{result.Automatic} cobros automáticos");
        if (result.Failed > 0) parts.Add(result.Failed == 1 ? "1 cobro devuelto al saldo" : $"{result.Failed} cobros devueltos al saldo");
        if (result.AccountsUpdated > 0) parts.Add(result.AccountsUpdated == 1 ? "1 cuenta de cobro al día" : $"{result.AccountsUpdated} cuentas de cobro al día");
        return new JobOutcome(string.Join("; ", parts), []);
    }
}
