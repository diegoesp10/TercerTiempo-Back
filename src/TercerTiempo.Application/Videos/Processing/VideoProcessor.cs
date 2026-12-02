using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos.Processing;

// Comprime los vídeos de la cola de uno en uno. Mientras uno se comprime se sigue sirviendo el original; al acabar se
// sustituye por el comprimido y se borra el original. Si falla, el original se queda y el vídeo sigue viéndose.
// Primero se mira qué es y, si ya se reproduce en el navegador, se prueba a comprimir unos trozos (TranscodePlan): las dos
// cosas leen el original del almacén por su enlace, sin bajarlo. Solo si comprimirlo merece la pena se baja una copia a la
// carpeta de trabajo y ffmpeg la comprime entera. El avance va a 0 mientras se prepara y a 100 mientras se guarda el
// comprimido: la página dice así en qué fase está.
public sealed class VideoProcessor(
    IMatchVideoStore videos,
    IMatchStore matches,
    ITeamStore teams,
    IClubStore clubs,
    IVideoStorage storage,
    IVideoTranscoder transcoder,
    IVideoJobLog jobs,
    Analysis.VideoAnalysisQueue analysisQueue,
    IOptions<VideoProcessingOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<VideoProcessor> logger)
{
    private static readonly TimeSpan ProgressSaveInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProcessingLinkLifetime = TimeSpan.FromHours(1);

    // El siguiente vídeo pendiente, ya marcado como en proceso; null si no hay ninguno.
    public async Task<MatchVideo?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        var video = await videos.GetNextPendingAsync(options.Value.MaxAttempts, cancellationToken);
        if (video is null) return null;

        video.StartProcessing(clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return video;
    }

    // Lo que se quedó a medias cuando el servicio se paró vuelve a la cola.
    public async Task<int> RequeueInterruptedAsync(CancellationToken cancellationToken)
    {
        var interrupted = await videos.GetProcessingAsync(cancellationToken);
        foreach (var video in interrupted) video.Requeue();
        if (interrupted.Count > 0) await unitOfWork.SaveChangesAsync(cancellationToken);
        return interrupted.Count;
    }

    public async Task ProcessAsync(MatchVideo video, CancellationToken cancellationToken)
    {
        var label = await LabelAsync(video, cancellationToken);
        var runId = await jobs.StartedAsync(JobNames.VideoTranscode, label, cancellationToken);
        var started = clock.GetUtcNow();
        var originalKey = video.StorageKey;
        var originalSize = video.SizeBytes;
        string? newKey = null;
        VideoLocalCopy? copy = null;

        try
        {
            async Task<string> LocalAsync() => (copy ??= await storage.LocalCopyAsync(video.StorageKey, cancellationToken)).Path;

            var link = await storage.ProcessingLinkAsync(video.StorageKey, ProcessingLinkLifetime, cancellationToken);
            var input = link?.AbsoluteUri ?? await LocalAsync();
            VideoProbe probe;
            try
            {
                probe = await transcoder.ProbeAsync(input, cancellationToken);
            }
            catch (VideoTranscodeException ex) when (link is not null)
            {
                // El almacén no deja leerlo por el enlace: se baja entero, como se hacía antes.
                logger.LogWarning("Vídeo {Video} ({Label}): no se pudo leer por su enlace ({Error}); se baja entero", video.Id, label, ex.Message);
                input = await LocalAsync();
                probe = await transcoder.ProbeAsync(input, cancellationToken);
            }
            var decision = TranscodePlan.Decide(probe, options.Value);

            if (decision is TranscodeDecision.Sample sample)
            {
                var starts = TranscodePlan.SampleStarts(probe.DurationSeconds, options.Value);
                var sampled = await transcoder.SampleBitrateAsync(input, storage.NewWorkFile(".mp4"), sample.Profile, starts, options.Value.SampleSeconds, cancellationToken);
                logger.LogInformation("Vídeo {Video} ({Label}): {Bitrate} kbps; comprimido, unos {Sampled} kbps ({Saving} % menos)",
                    video.Id, label, probe.BitrateBps / 1000, sampled / 1000, TranscodePlan.SavingPercent(probe, sampled));
                decision = TranscodePlan.AfterSample(probe, sampled, sample.Profile, options.Value);
            }

            if (decision is TranscodeDecision.Keep keep)
            {
                video.KeepOriginal(Seconds(probe.DurationSeconds), probe.Height, clock.GetUtcNow());
                await unitOfWork.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Vídeo {Video} ({Label}): se deja tal cual, {Reason}", video.Id, label, keep.Reason);
                await jobs.FinishedAsync(runId, true, $"{label}: se deja tal cual, {keep.Reason}.", null, CancellationToken.None);
                await QueueAnalysisAsync(video);
                return;
            }

            var profile = ((TranscodeDecision.Transcode)decision).Profile;
            logger.LogInformation("Vídeo {Video} ({Label}): comprimiendo {Size} GB, {Height}p a {Bitrate} kbps, CRF {Crf} preset {Preset}",
                video.Id, label, Gb(originalSize), probe.Height, probe.BitrateBps / 1000, profile.Crf, profile.Preset);

            copy ??= await storage.LocalCopyAsync(video.StorageKey, cancellationToken);
            var lastSave = started;
            var work = storage.NewWorkFile(".mp4");
            var result = await transcoder.TranscodeAsync(copy.Path, work, profile, async (percent, token) =>
            {
                var now = clock.GetUtcNow();
                if (percent == video.ProcessingProgress || now - lastSave < ProgressSaveInterval) return;
                video.ReportProgress(percent);
                await unitOfWork.SaveChangesAsync(token);
                lastSave = now;
            }, cancellationToken);
            await copy.DisposeAsync();
            copy = null;

            // Lo que no pasa por la prueba (uno corto) puede salir más pesado: algo muy movido o ya muy comprimido. Si el
            // original ya se ve en el navegador, se queda el original; si no, el comprimido hace falta igual para verlo.
            if (TranscodePlan.Playable(probe, options.Value) && result.SizeBytes >= originalSize)
            {
                storage.DiscardWorkFile(work);
                video.KeepOriginal(Seconds(probe.DurationSeconds), probe.Height, clock.GetUtcNow());
                await unitOfWork.SaveChangesAsync(cancellationToken);
                var kept = $"{label}: se deja tal cual, comprimido ocupaba más ({Gb(result.SizeBytes)} GB frente a {Gb(originalSize)} GB).";
                logger.LogInformation("Vídeo {Video}: {Summary}", video.Id, kept);
                await jobs.FinishedAsync(runId, true, kept, null, CancellationToken.None);
                await QueueAnalysisAsync(video);
                return;
            }

            video.ReportProgress(100);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            newKey = await storage.PublishAsync(work, await ObjectNameAsync(video, cancellationToken), "video/mp4", cancellationToken);

            video.Compressed(newKey, result.SizeBytes, "video/mp4", MatchVideoNames.FileName(video.Title, null, "video/mp4"),
                Seconds(result.DurationSeconds), result.Height, clock.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
            newKey = null;

            // El comprimido ya está guardado y es el que se sirve: si el original no se puede borrar (alguien lo está
            // descargando en Windows, un disco de red caído) se queda como sobrante, pero el vídeo no se da por fallido.
            await DiscardAsync(originalKey);

            var minutes = Math.Max(1, (int)Math.Round((clock.GetUtcNow() - started).TotalMinutes));
            var summary = $"{label}: de {Gb(originalSize)} GB a {Gb(result.SizeBytes)} GB ({result.Height}p) en {minutes} min.";
            logger.LogInformation("Vídeo {Video}: {Summary}", video.Id, summary);
            await jobs.FinishedAsync(runId, true, summary, null, CancellationToken.None);
            await QueueAnalysisAsync(video);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await DiscardAsync(newKey);
            // Eliminado mientras se comprimía (no hay nada que guardar) o apagado del servicio (vuelve a la cola).
            if (!await videos.IsDeletedAsync(video.Id, CancellationToken.None))
            {
                video.Requeue();
                await TrySaveAsync();
            }
            await jobs.FinishedAsync(runId, false, $"{label}: compresión interrumpida.", null, CancellationToken.None);
            throw;
        }
        catch (ConcurrentChangeException)
        {
            // Otro proceso tocó la fila (lo normal: se eliminó el vídeo): lo que haya en disco de más se quita y no se
            // sobreescribe nada.
            await DiscardAsync(newKey);
            logger.LogInformation("Vídeo {Video} ({Label}): cambió mientras se comprimía, se descarta el resultado", video.Id, label);
            await jobs.FinishedAsync(runId, false, $"{label}: el vídeo cambió mientras se comprimía.", null, CancellationToken.None);
        }
        catch (Exception ex)
        {
            await DiscardAsync(newKey);
            logger.LogError(ex, "Vídeo {Video} ({Label}): no se pudo comprimir", video.Id, label);
            if (video.Status == VideoStatus.Processing)
            {
                video.FailProcessing(ex.Message, clock.GetUtcNow());
                await TrySaveAsync();
            }
            await jobs.FinishedAsync(runId, false, $"{label}: no se pudo comprimir; se sirve el original.", ex.Message, CancellationToken.None);
        }
        finally
        {
            if (copy is not null) await copy.DisposeAsync();
        }
    }

    // El vídeo ya está listo: pasa a la cola de análisis. Si eso falla, la compresión no se da por mala.
    private async Task QueueAnalysisAsync(MatchVideo video)
    {
        try
        {
            if (await analysisQueue.EnqueueAsync(video, CancellationToken.None))
                logger.LogInformation("Vídeo {Video}: en cola para analizarse", video.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Vídeo {Video}: no se pudo poner en la cola de análisis", video.Id);
        }
    }

    private async Task DiscardAsync(string? key)
    {
        if (key is null) return;
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "No se pudo borrar el archivo descartado {Key}", key);
        }
    }

    private async Task TrySaveAsync()
    {
        try
        {
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "No se pudo guardar el estado del vídeo");
        }
    }

    // El comprimido va en la misma carpeta que el original y con el mismo nombre, en .mp4.
    private async Task<VideoObjectName> ObjectNameAsync(MatchVideo video, CancellationToken cancellationToken)
    {
        var match = await matches.GetByIdAsync(video.MatchId, cancellationToken);
        return match is null
            ? new VideoObjectName("sin-partido", video.Id.ToString("N"), ".mp4")
            : await VideoObjectNames.ForAsync(video.TeamId, match, video.Part, ".mp4", clubs, teams, cancellationToken);
    }

    private async Task<string> LabelAsync(MatchVideo video, CancellationToken cancellationToken)
    {
        var part = video.Part switch
        {
            VideoPart.FirstHalf => "1ª parte",
            VideoPart.SecondHalf => "2ª parte",
            _ => "partido completo",
        };
        var match = await matches.GetByIdAsync(video.MatchId, cancellationToken);
        if (match is null) return $"{video.Title} ({part})";

        var names = (await teams.GetByIdsAsync([match.HomeTeamId, match.AwayTeamId], cancellationToken)).ToDictionary(t => t.Id, t => t.Name);
        return $"{names.GetValueOrDefault(match.HomeTeamId, "Local")} - {names.GetValueOrDefault(match.AwayTeamId, "Visitante")} ({part})";
    }

    private static int Seconds(double seconds) => (int)Math.Round(seconds);

    private static string Gb(long bytes) => (bytes / (1024d * 1024 * 1024)).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("es-ES"));
}
