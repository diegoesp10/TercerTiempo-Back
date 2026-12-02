using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Push;
using TercerTiempo.Domain.Alerts;

namespace TercerTiempo.Infrastructure.Push;

internal sealed class PushSignal
{
    private readonly Lock _lock = new();
    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Signal()
    {
        lock (_lock) _signal.TrySetResult();
    }

    public Task WhenSignalled()
    {
        lock (_lock)
        {
            if (_signal.Task.IsCompleted) _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _signal.Task;
        }
    }
}

// Al guardarse avisos nuevos, despierta al proceso que los manda como notificaciones push, sin esperar a su repaso.
internal sealed class PushAlertInterceptor(PushSignal signal) : SaveChangesInterceptor
{
    private static readonly object Marker = new();
    private readonly ConditionalWeakTable<DbContext, object> _pending = [];

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Track(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Track(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Flush(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Flush(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context is { } context) _pending.Remove(context);
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context) _pending.Remove(context);
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void Track(DbContext? context)
    {
        if (context is not null && context.ChangeTracker.Entries<Alert>().Any(e => e.State == EntityState.Added))
            _pending.AddOrUpdate(context, Marker);
    }

    private void Flush(DbContext? context)
    {
        if (context is not null && _pending.Remove(context)) signal.Signal();
    }
}

// Manda los avisos nuevos como notificaciones push: al momento cuando los guarda la API y, cada medio minuto, los que
// hayan llegado de otro proceso (el servicio de vídeo) o se quedaran a medias.
internal sealed class PushDispatchWorker(
    IServiceScopeFactory scopes,
    PushSignal signal,
    TimeProvider clock,
    ILogger<PushDispatchWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var wake = signal.WhenSignalled();
            try
            {
                PushDispatchResult result;
                do
                {
                    using var scope = scopes.CreateScope();
                    result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<DispatchPushesCommand, PushDispatchResult>>()
                        .Handle(new DispatchPushesCommand(), stoppingToken);
                    if (result.Alerts > 0 || result.Removed > 0)
                        logger.LogInformation("Notificaciones push: {Alerts} avisos, {Delivered} entregadas, {Removed} dispositivos quitados",
                            result.Alerts, result.Delivered, result.Removed);
                }
                while (result.More && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error al mandar las notificaciones push");
            }

            try { await Task.WhenAny(wake, Task.Delay(Idle, clock, stoppingToken)); }
            catch (OperationCanceledException) { return; }
        }
    }
}
