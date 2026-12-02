using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos.Analysis;

namespace TercerTiempo.Infrastructure.Videos.AnalysisWorker;

// El bucle del trabajador de análisis. Se presenta con un primer latido (que devuelve a la cola lo que dejó a medias un
// proceso anterior de este equipo), late cada medio minuto (la app sabe así que hay un trabajador conectado), pide trabajo
// cada AnalysisWorker:PollSeconds mientras la cola está vacía y analiza los vídeos de uno en uno (la GPU es una). Cada hora
// borra las copias de los vídeos que el club ha eliminado. Al apagarse devuelve a la cola lo que tuviera a medias y se
// despide. Nunca toca la base ni el disco del servidor.
internal sealed class AnalysisWorkerService(
    IAnalyzerApi api,
    AnalysisJobRunner runner,
    AnalyzerLocalCopies copies,
    IOptions<AnalysisWorkerOptions> options,
    AnalysisWorkerTimings timings,
    TimeProvider clock,
    ILogger<AnalysisWorkerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var started = clock.GetUtcNow();
        logger.LogInformation("Trabajador de análisis {Instance} en marcha contra {Server}; {Files}", AnalyzerInstance.Current,
            AnalysisWorkerRegistration.ServerAddress(settings.Server),
            string.IsNullOrWhiteSpace(settings.SharedVideosDirectory)
                ? $"baja los vídeos a {copies.WorkDirectory}"
                : $"lee los vídeos de {settings.SharedVideosDirectory} (los baja a {copies.WorkDirectory} si no están ahí)");

        try
        {
            await IntroduceAsync(started, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeat = HeartbeatAsync(started, heartbeatStop.Token);
        var poll = TimeSpan.FromSeconds(Math.Max(5, settings.PollSeconds));
        var nextCleanUp = DateTimeOffset.MinValue;
        var failures = 0;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var wait = poll;
                try
                {
                    if (clock.GetUtcNow() >= nextCleanUp)
                    {
                        await CleanUpAsync(stoppingToken);
                        nextCleanUp = clock.GetUtcNow() + timings.CleanUp;
                    }

                    var job = await api.ClaimAsync(stoppingToken);
                    if (failures > 0) logger.LogInformation("Vuelve la conexión con el servidor");
                    failures = 0;
                    if (job is not null)
                    {
                        await runner.RunAsync(job, stoppingToken);
                        continue;
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (AnalyzerKeyRejectedException ex)
                {
                    if (failures++ == 0) logger.LogError("{Reason} Se vuelve a probar cada {Minutes:0} min.", ex.Message, timings.KeyRejected.TotalMinutes);
                    wait = timings.KeyRejected;
                }
                catch (AnalyzerServerException ex)
                {
                    if (failures++ == 0) logger.LogWarning("No se pudo pedir trabajo al servidor ({Reason}); se sigue intentando", ex.Message);
                    wait = timings.Backoff(failures - 1) > poll ? timings.Backoff(failures - 1) : poll;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "El trabajador de análisis falló; se vuelve a intentar en {Seconds:0} s", poll.TotalSeconds);
                }

                try
                {
                    await Task.Delay(wait, clock, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            await heartbeatStop.CancelAsync();
            await heartbeat;
            await SignOffAsync();
        }
    }

    // El primer latido, con fresh: hasta que el servidor conteste no se pide trabajo.
    private async Task IntroduceAsync(DateTimeOffset started, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var response = await api.HeartbeatAsync(new AnalyzerHeartbeatRequest(started, Fresh: true), cancellationToken);
                if (response.Recovered > 0)
                    logger.LogInformation("{Count} análisis que este equipo dejó a medias vuelven a la cola (o fallan, si no quedan intentos)", response.Recovered);
                logger.LogInformation("Conectado: atiende la cola de análisis");
                return;
            }
            catch (AnalyzerKeyRejectedException ex)
            {
                if (attempt == 0) logger.LogError("{Reason} Se vuelve a probar cada {Minutes:0} min.", ex.Message, timings.KeyRejected.TotalMinutes);
                await Task.Delay(timings.KeyRejected, clock, cancellationToken);
            }
            catch (AnalyzerServerException ex)
            {
                if (attempt == 0) logger.LogWarning("No se llega al servidor ({Reason}); se sigue intentando", ex.Message);
                await Task.Delay(timings.Backoff(attempt), clock, cancellationToken);
            }
        }
    }

    private async Task HeartbeatAsync(DateTimeOffset started, CancellationToken cancellationToken)
    {
        var failing = false;
        while (true)
        {
            try
            {
                await Task.Delay(timings.Heartbeat, clock, cancellationToken);
                var response = await api.HeartbeatAsync(new AnalyzerHeartbeatRequest(started), cancellationToken);
                if (response.Recovered > 0)
                    logger.LogInformation("{Count} análisis de un trabajador que dejó de dar señales vuelven a la cola", response.Recovered);
                failing = false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is AnalyzerServerException or AnalyzerKeyRejectedException)
            {
                // Una vez por racha: sin conexión no hay latido, pero no hace falta repetirlo cada medio minuto.
                if (!failing) logger.LogWarning("No se pudo mandar el latido al servidor ({Reason})", ex.Message);
                failing = true;
            }
        }
    }

    private async Task CleanUpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await copies.CleanUpAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is AnalyzerServerException or AnalyzerKeyRejectedException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("No se pudo repasar qué copias de vídeos sobran ({Reason}); se vuelve a mirar más tarde", ex.Message);
        }
    }

    // Al pararse con orden se despide: la app deja de contar con él enseguida, sin esperar a que caduque el latido.
    private async Task SignOffAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await api.ForgetAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is AnalyzerServerException or AnalyzerKeyRejectedException or OperationCanceledException)
        {
            logger.LogDebug("No se pudo despedir del servidor al parar: {Reason}", ex.Message);
        }
    }
}
