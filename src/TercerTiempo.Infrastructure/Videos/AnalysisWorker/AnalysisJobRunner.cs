using System.Globalization;
using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos.Analysis;

namespace TercerTiempo.Infrastructure.Videos.AnalysisWorker;

// Un análisis de principio a fin en el equipo del trabajador: el vídeo (del volumen compartido o bajado por la API), el
// analizador con sus avisos al servidor y, al acabar, el resultado o el fallo. Si el servidor dice que se pare (cancelado,
// vídeo borrado, ya no es suyo) se deja sin devolver nada, solo se le avisa para que cierre su ejecución en «Trabajos»; si
// el trabajador se apaga a medias, el vídeo vuelve a la cola.
internal sealed class AnalysisJobRunner(
    IAnalyzerApi api,
    IVideoAnalyzer analyzer,
    AnalyzerLocalCopies copies,
    AnalysisWorkerTimings timings,
    TimeProvider clock,
    ILogger<AnalysisJobRunner> logger)
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    public async Task RunAsync(AnalyzerJob job, CancellationToken stoppingToken)
    {
        var control = new VideoAnalysisControl();
        control.Set(job.Paused);
        await using var reporter = new JobReporter(api, job, control, timings, clock, logger);
        reporter.Start();

        logger.LogInformation("Vídeo {Video} ({Label}): analizando, intento {Attempt}{Pitch}{Roster}{Paused}", job.VideoId, job.Label, job.Attempt,
            job.PitchLengthM is { } length ? string.Create(Spanish, $", campo de {length:0.#} × {job.PitchWidthM:0.#} m") : "",
            job.Roster is { } roster ? $", con los dorsales del acta oficial ({roster.Teams.Sum(t => t.Players.Count)} jugadores)" : ", sin acta oficial",
            job.Paused ? " (en pausa: empieza al reanudarlo en la app)" : "");

        var started = clock.GetUtcNow();
        AnalyzerFiles files;
        VideoAnalysisRun run;
        using (var running = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, reporter.Stopped))
        {
            try
            {
                files = copies.Shared(job) ?? await copies.DownloadAsync(job, reporter, running.Token);
                run = await analyzer.AnalyzeAsync(
                    new VideoAnalysisRequest(job.VideoId, job.Label, files.VideoPath, files.OutputFolder, job.OurTeam, job.RivalTeam, job.PitchLengthM, job.PitchWidthM, job.Roster),
                    reporter.OnUpdateAsync,
                    control,
                    running.Token);
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                // El trabajador se apaga: el vídeo vuelve a la cola sin gastar un intento (o se queda en pausa si lo estaba).
                logger.LogInformation("Vídeo {Video}: el trabajador se apaga a medias; el vídeo vuelve a la cola", job.VideoId);
                await ReleaseAsync(job);
                throw new OperationCanceledException(stoppingToken);
            }
            catch (Exception) when (reporter.Stopped.IsCancellationRequested)
            {
                await StoppedAsync(job);
                return;
            }
            catch (AnalyzerJobGoneException ex)
            {
                // El servidor no deja bajar el vídeo (404). Si es porque el análisis ya no es suyo, lo dice el último aviso y se
                // deja sin más; si sigue siéndolo (el enlace caducó o el archivo no está), se da por fallido para no pedirlo una y
                // otra vez: vuelve a la cola, con un enlace nuevo, mientras queden intentos.
                await FlushAsync(reporter);
                if (reporter.Stopped.IsCancellationRequested)
                {
                    await StoppedAsync(job);
                    return;
                }
                logger.LogWarning("Vídeo {Video} ({Label}): {Reason}", job.VideoId, job.Label, ex.Message);
                await FailAsync(job, "No se pudo bajar el vídeo del servidor (el enlace caducó o el archivo no está disponible).", definitive: false, stoppingToken);
                return;
            }
            catch (Exception ex)
            {
                // Un VideoAnalysisException es un fallo del propio análisis (sin GPU, vídeo ilegible, analizador colgado) y no
                // se reintenta; lo demás (la red, el disco) es pasajero y vuelve a la cola mientras queden intentos.
                var definitive = ex is VideoAnalysisException;
                if (definitive) logger.LogWarning("Vídeo {Video} ({Label}): no se pudo analizar: {Reason}", job.VideoId, job.Label, ex.Message);
                else logger.LogError(ex, "Vídeo {Video} ({Label}): no se pudo analizar", job.VideoId, job.Label);

                await FlushAsync(reporter);
                await FailAsync(job, ex.Message, definitive, stoppingToken);
                return;
            }
        }

        await FlushAsync(reporter);
        await DeliverAsync(job, run, files, started, stoppingToken);
    }

    // Las últimas líneas del registro antes del resultado o del fallo (suelen explicar lo que ha pasado).
    private async Task FlushAsync(JobReporter reporter)
    {
        using var timeout = new CancellationTokenSource(timings.Request);
        try
        {
            await reporter.FlushAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Se entrega igualmente.
        }
    }

    private async Task DeliverAsync(AnalyzerJob job, VideoAnalysisRun run, AnalyzerFiles files, DateTimeOffset started, CancellationToken stoppingToken)
    {
        var result = new AnalyzerResult(job.JobRunId, files.OutputKey, run.AnalyzerName, run.AnalyzerVersion, run.Models, run.ProposalJson, run.Frames,
            run.BallFramesPct, run.CalibratedFramesPct, run.AnalyzedSeconds, run.PitchLengthM, run.PitchWidthM, run.ReadFramesPct, Crops(job, run.Crops));
        var minutes = Math.Max(1, (int)Math.Round((clock.GetUtcNow() - started).TotalMinutes));

        try
        {
            var accepted = await PersistAsync(ct => api.CompleteAsync(job.AnalysisId, result, ct), timings.ResultPatience, stoppingToken);
            if (accepted)
                logger.LogInformation("Vídeo {Video}: análisis entregado en {Minutes} min ({Analyzer} {Version}, balón a la vista en el {Ball:0.#} % de los fotogramas, campo calibrado en el {Calibrated:0.#} %, {Crops} recortes)",
                    job.VideoId, minutes, run.AnalyzerName, run.AnalyzerVersion, run.BallFramesPct, run.CalibratedFramesPct, result.Crops.Count);
            else
                logger.LogInformation("Vídeo {Video}: terminado, pero el servidor ya no espera este análisis (cancelado o devuelto a la cola)", job.VideoId);
        }
        catch (AnalyzerServerException ex) when (!ex.Transient)
        {
            // No cabe o no se puede leer: repetir la entrega no va a servir.
            logger.LogError("Vídeo {Video}: el servidor no acepta el resultado: {Reason}", job.VideoId, ex.Message);
            await FailAsync(job, $"El servidor no aceptó el resultado del análisis: {ex.Message}", definitive: true, stoppingToken);
        }
        catch (Exception ex) when (ex is AnalyzerServerException or AnalyzerKeyRejectedException or OperationCanceledException)
        {
            // Se queda «en marcha» a nombre de este proceso: si no vuelve, al arrancar el trabajador otra vez vuelve a la cola.
            logger.LogError("Vídeo {Video}: no se pudo entregar el resultado ({Reason}); la salida queda en {Folder}", job.VideoId, ex.Message, files.OutputFolder);
        }
    }

    private async Task FailAsync(AnalyzerJob job, string message, bool definitive, CancellationToken stoppingToken)
    {
        var text = string.IsNullOrWhiteSpace(message) ? "El analizador falló sin dar el motivo." : message.Trim();
        if (text.Length > AnalyzerProtocol.MaxFailureLength) text = text[..AnalyzerProtocol.MaxFailureLength];
        try
        {
            await PersistAsync(ct => api.FailAsync(job.AnalysisId, new AnalyzerFailure(job.JobRunId, text, definitive), ct), timings.FailurePatience, stoppingToken);
        }
        catch (Exception ex) when (ex is AnalyzerServerException or AnalyzerKeyRejectedException or OperationCanceledException)
        {
            logger.LogError("Vídeo {Video}: no se pudo avisar del fallo al servidor ({Reason})", job.VideoId, ex.Message);
        }
    }

    // El servidor ya no espera este análisis. No hay nada que entregar, pero se le dice con …/release para que cierre su
    // ejecución en «Trabajos»; como ya no es de este proceso, no lo devuelve a la cola. Un intento corto: si no llega, la
    // ejecución se queda abierta y nada más.
    private async Task StoppedAsync(AnalyzerJob job)
    {
        logger.LogInformation("Vídeo {Video}: análisis detenido sin entregar nada (cancelado en la app, vídeo eliminado o ya no es de este trabajador)", job.VideoId);
        using var timeout = new CancellationTokenSource(timings.ReleasePatience);
        try
        {
            await api.ReleaseAsync(job.AnalysisId, new AnalyzerRelease(job.JobRunId), timeout.Token);
        }
        catch (Exception ex) when (ex is AnalyzerServerException or AnalyzerKeyRejectedException or OperationCanceledException)
        {
            logger.LogWarning("Vídeo {Video}: no se pudo avisar al servidor de que se ha parado ({Reason})", job.VideoId, ex.Message);
        }
    }

    // Con el trabajador ya parándose: un intento corto, sin esperar a nada más.
    private async Task ReleaseAsync(AnalyzerJob job)
    {
        using var timeout = new CancellationTokenSource(timings.ReleasePatience);
        try
        {
            await api.ReleaseAsync(job.AnalysisId, new AnalyzerRelease(job.JobRunId), timeout.Token);
        }
        catch (Exception ex) when (ex is AnalyzerServerException or AnalyzerKeyRejectedException or OperationCanceledException)
        {
            logger.LogWarning("Vídeo {Video}: no se pudo devolver a la cola ({Reason}); vuelve solo al arrancar el trabajador otra vez", job.VideoId, ex.Message);
        }
    }

    // Repite la llamada ante fallos pasajeros (y una clave rechazada, por si se está cambiando) hasta `patience`; el último
    // fallo, o uno que no sea pasajero, sale tal cual.
    private async Task<T> PersistAsync<T>(Func<CancellationToken, Task<T>> call, TimeSpan patience, CancellationToken stoppingToken)
    {
        var deadline = clock.GetUtcNow() + patience;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // La llamada en sí no se corta al apagarse (ya está todo hecho): solo su propio tiempo máximo.
                return await call(CancellationToken.None);
            }
            catch (Exception ex) when (Retryable(ex) && clock.GetUtcNow() < deadline && !stoppingToken.IsCancellationRequested)
            {
                var wait = ex is AnalyzerKeyRejectedException ? timings.KeyRejected : timings.Backoff(attempt);
                logger.LogWarning("No se pudo hablar con el servidor ({Reason}); se vuelve a intentar en {Seconds:0} s", ex.Message, wait.TotalSeconds);
                await Task.Delay(wait, clock, stoppingToken);
            }
        }

        static bool Retryable(Exception ex) => ex is AnalyzerKeyRejectedException || ex is AnalyzerServerException { Transient: true };
    }

    // Los recortes de cada jugador, sin pasar de lo que cabe en una petición: si no caben todos, los primeros.
    private IReadOnlyList<AnalyzerCrop> Crops(AnalyzerJob job, IReadOnlyDictionary<int, byte[]> crops)
    {
        var list = new List<AnalyzerCrop>();
        long total = 0;
        var left = 0;
        foreach (var (tracklet, content) in crops.OrderBy(c => c.Key))
        {
            if (content.Length is 0 or > AnalyzerProtocol.MaxCropBytes) continue;
            if (list.Count >= AnalyzerProtocol.MaxCrops || total + content.Length > AnalyzerProtocol.MaxCropsTotalBytes)
            {
                left++;
                continue;
            }
            list.Add(new AnalyzerCrop(tracklet, content));
            total += content.Length;
        }
        if (left > 0) logger.LogWarning("Vídeo {Video}: {Left} recortes se quedan fuera (no caben en el resultado)", job.VideoId, left);
        return list;
    }
}
