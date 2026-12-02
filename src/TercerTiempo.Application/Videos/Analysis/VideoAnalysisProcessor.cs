using System.Globalization;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos.Analysis;

// Pone en la cola de análisis un vídeo cuyo archivo ya no va a cambiar. Lo llama el compresor al terminar; el trabajador
// de análisis lo recoge la próxima vez que pida trabajo.
public sealed class VideoAnalysisQueue(
    IMatchVideoAnalysisStore analyses,
    IOptions<VideoAnalysisOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
    // true si el vídeo ha entrado en la cola (false si el análisis está desactivado o ya tenía uno).
    public async Task<bool> EnqueueAsync(MatchVideo video, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled || !MatchVideoAnalysis.CanAnalyze(video)) return false;
        if (await analyses.GetByVideoAsync(video.Id, cancellationToken) is not null) return false;

        analyses.Add(MatchVideoAnalysis.Queue(video, clock.GetUtcNow()));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// La cola de análisis vista desde el servicio de vídeo, que es quien la guarda: el trabajador de análisis (en el equipo
// con la GPU, por /media/analyzer) pide el siguiente vídeo, cuenta cómo va y recibe si sigue, se pausa o lo deja, y al
// final devuelve la propuesta o el fallo. Los vídeos se analizan de uno en uno por trabajador (la GPU es una). Si falla,
// el vídeo y el acta siguen como estaban: el análisis queda fallido con el motivo y se puede volver a pedir. Lo que un
// trabajador deja a medias al morir (sin latido durante Analysis:LeaseMinutes) vuelve a la cola.
public sealed class VideoAnalysisProcessor(
    IMatchVideoAnalysisStore analyses,
    IMatchVideoStore videos,
    IMatchStore matches,
    ITeamStore teams,
    IOfficialSheetStore sheets,
    IVideoAnalyzerHeartbeatStore heartbeats,
    IAnalyzerVideoLinks links,
    IVideoStorage storage,
    IVideoJobLog jobs,
    IOptions<VideoAnalysisOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<VideoAnalysisProcessor> logger)
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    // El trabajador pregunta cada pocos segundos (así nota enseguida una pausa o una cancelación); sin nada nuevo que
    // contar, el latido del análisis se guarda como mucho cada tanto.
    internal static readonly TimeSpan BeatSaveInterval = TimeSpan.FromSeconds(15);

    // Si al guardar la fila ha cambiado (una pausa pedida desde la app a la vez), se relee y se vuelve a aplicar.
    private const int MaxRetries = 3;

    private int MaxAttempts => Math.Max(1, options.Value.MaxAttempts);

    private TimeSpan Lease => TimeSpan.FromMinutes(Math.Max(2, options.Value.LeaseMinutes));

    private TimeSpan DownloadLink => TimeSpan.FromMinutes(Math.Max(5, options.Value.DownloadLinkMinutes));

    // El latido del trabajador (la app avisa si no hay ninguno encendido) y, de paso, lo que otros dejaron a medias.
    public async Task<AnalyzerHeartbeatResponse> HeartbeatAsync(AnalyzerCaller caller, AnalyzerHeartbeatRequest request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var startedAt = request.StartedAt > now || request.StartedAt < now.AddDays(-30) ? now : request.StartedAt;
        await heartbeats.BeatAsync(caller.WorkerId, startedAt, now, cancellationToken);
        return new AnalyzerHeartbeatResponse(await RecoverAsync(caller, request.Fresh, cancellationToken));
    }

    // Al pararse con orden se despide: la app deja de contar con él enseguida, sin esperar a que caduque el latido.
    public Task ForgetAsync(AnalyzerCaller caller, CancellationToken cancellationToken) =>
        heartbeats.RemoveAsync(caller.WorkerId, cancellationToken);

    // El siguiente vídeo de la cola (o el que ya tenía este mismo proceso, si lo vuelve a pedir: perdió la respuesta o se
    // reinició la conexión); null si no hay nada que hacer.
    public async Task<AnalyzerJob?> ClaimAsync(AnalyzerCaller caller, CancellationToken cancellationToken)
    {
        await RecoverAsync(caller, fresh: false, cancellationToken);

        var now = clock.GetUtcNow();
        var analysis = (await analyses.GetRunningAsync(cancellationToken)).FirstOrDefault(a => a.WorkerId == caller.WorkerId);
        if (analysis is not null)
        {
            logger.LogInformation("Vídeo {Video}: se vuelve a entregar a {Worker}, que ya lo tenía", analysis.VideoId, caller.WorkerId);
        }
        else
        {
            analysis = await analyses.GetNextPendingAsync(MaxAttempts, cancellationToken);
            if (analysis is null) return null;

            analysis.Start(now, caller.WorkerId);
            try
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (ConcurrentChangeException)
            {
                // Otro trabajador se lo quedó antes: el siguiente, en la próxima vuelta.
                await analyses.DiscardChangesAsync(analysis, CancellationToken.None);
                return null;
            }
        }

        var video = await videos.GetByIdAsync(analysis.VideoId, cancellationToken);
        if (video is null || video.IsDeleted)
        {
            analysis.Fail("El vídeo se ha eliminado.", now);
            await TrySaveAsync();
            return null;
        }

        var context = await ContextAsync(video, cancellationToken);
        logger.LogInformation("Vídeo {Video} ({Label}): lo analiza {Worker} (intento {Attempt}){Pitch}{Roster}", video.Id, context.Label, caller.WorkerId, analysis.Attempts,
            context.PitchLengthM is { } length ? $" en un campo de {length:0.#} × {context.PitchWidthM:0.#} m" : "",
            context.Roster is { } roster ? $", con los dorsales del acta oficial ({roster.Teams.Sum(t => t.Players.Count)} jugadores)" : ", sin acta oficial");

        var runId = await jobs.StartedAsync(JobNames.VideoAnalysis, context.Label, cancellationToken);
        var expires = now + DownloadLink;
        return new AnalyzerJob(
            analysis.Id, video.Id, context.Label, context.OurTeam, context.RivalTeam, context.PitchLengthM, context.PitchWidthM, context.Roster,
            analysis.Status == VideoAnalysisStatus.Paused, analysis.Attempts,
            new AnalyzerVideoFile(video.StorageKey, video.SizeBytes, video.ContentType, links.Create(video.Id, expires), expires),
            runId);
    }

    // Lo que cuenta el trabajador (avance, estado, registro) y, de vuelta, si sigue, se pausa o lo deja.
    public async Task<AnalyzerCommand> ReportAsync(AnalyzerCaller caller, Guid analysisId, AnalyzerReport report, CancellationToken cancellationToken)
    {
        var log = (report.Log ?? []).Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(AnalyzerProtocol.MaxLogLines).ToList();
        var changes = report.Percent is not null || report.Live is not null || log.Count > 0;
        var analysis = await analyses.GetByIdAsync(analysisId, cancellationToken);

        for (var attempt = 0; ; attempt++)
        {
            if (analysis is null || !Ours(analysis, caller)) return AnalyzerCommand.Stop;

            var now = clock.GetUtcNow();
            if (!changes && analysis.HeartbeatAt is { } beat && now - beat < BeatSaveInterval)
                return CommandFor(analysis);

            if (report.Percent is not null || report.Live is not null)
                analysis.ReportLive(report.Percent ?? analysis.Progress, report.Live?.Stage, report.Live is null ? null : LiveJson(report.Live), now);
            foreach (var line in log) analysis.AddLog(line, now);
            analysis.Beat(now);

            try
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return CommandFor(analysis);
            }
            catch (ConcurrentChangeException) when (attempt < MaxRetries)
            {
                if (!await analyses.DiscardChangesAsync(analysis, cancellationToken)) analysis = null;
            }
        }
    }

    // El análisis terminado: la propuesta, su calidad, los modelos y los recortes, en una sola transacción. false si ya no
    // era de quien lo manda (cancelado, vídeo eliminado, retomado por otro): no se guarda nada.
    public async Task<AnalyzerAck> CompleteAsync(AnalyzerCaller caller, Guid analysisId, AnalyzerResult result, CancellationToken cancellationToken)
    {
        var proposalJson = ValidProposal(result.ProposalJson);
        var models = ValidModels(result.Models);
        var crops = ValidCrops(result.Crops);

        var analysis = await analyses.GetByIdAsync(analysisId, cancellationToken);
        var label = await LabelAsync(analysis, cancellationToken);
        var outcome = new VideoAnalysisOutcome(
            OutputPath(result.OutputPath, analysis?.VideoId ?? Guid.Empty), result.AnalyzerName, result.AnalyzerVersion, Truncate(VideoAnalysisModel.Describe(models), 500),
            proposalJson, result.Frames, result.BallFramesPct, result.CalibratedFramesPct, result.AnalyzedSeconds, result.PitchLengthM, result.PitchWidthM, result.ReadFramesPct);
        var rows = crops.Select(c => new VideoAnalysisCrop(analysisId, c.Tracklet, c.Content)).ToList();

        for (var attempt = 0; ; attempt++)
        {
            if (analysis is null || !Ours(analysis, caller))
            {
                await StoppedAsync(analysisId, label, result.JobRunId);
                return new AnalyzerAck(false);
            }

            try
            {
                analysis.Complete(outcome, clock.GetUtcNow());
                await analyses.SaveResultAsync(analysis.Id, rows, cancellationToken);
                break;
            }
            catch (ConcurrentChangeException) when (attempt < MaxRetries)
            {
                if (!await analyses.DiscardChangesAsync(analysis, cancellationToken)) analysis = null;
            }
        }

        var minutes = Math.Max(1, (int)Math.Round((clock.GetUtcNow() - (analysis.StartedAt ?? clock.GetUtcNow())).TotalMinutes - analysis.PausedSeconds / 60.0));
        var read = result.ReadFramesPct is { } pct && pct < MatchVideoAnalysis.LowReadFramesPct
            ? string.Create(Spanish, $" Solo se pudo leer el {pct:0.#} % de los fotogramas del tramo.")
            : "";
        var proposal = VideoProposal.Parse(proposalJson);
        var players = proposal.Identified
            ? $"{proposal.Players.Count} jugadores identificados por el dorsal"
            : $"{crops.Count} jugadores seguidos";
        var summary = string.Create(Spanish,
            $"{label}: {players}, balón a la vista en el {result.BallFramesPct:0.#} % de los fotogramas y campo calibrado en el {result.CalibratedFramesPct:0.#} %, en {minutes} min con {analysis.Analyzer}.{read}");
        logger.LogInformation("Vídeo {Video}: {Summary} ({Worker})", analysis.VideoId, summary, caller.WorkerId);
        await jobs.FinishedAsync(result.JobRunId, true, summary, null, CancellationToken.None);
        return new AnalyzerAck(true);
    }

    // No se pudo analizar. Un fallo del propio análisis (sin GPU, vídeo ilegible, analizador colgado) no se reintenta; uno
    // pasajero (la red, el disco) vuelve a la cola mientras queden intentos.
    public async Task<AnalyzerAck> FailAsync(AnalyzerCaller caller, Guid analysisId, AnalyzerFailure failure, CancellationToken cancellationToken)
    {
        var message = Truncate(string.Join(' ', (failure.Message ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), AnalyzerProtocol.MaxFailureLength);
        if (message.Length == 0) message = "El analizador falló sin dar el motivo.";

        var analysis = await analyses.GetByIdAsync(analysisId, cancellationToken);
        var label = await LabelAsync(analysis, cancellationToken);
        var retry = false;
        for (var attempt = 0; ; attempt++)
        {
            if (analysis is null || !Ours(analysis, caller))
            {
                await StoppedAsync(analysisId, label, failure.JobRunId);
                return new AnalyzerAck(false);
            }

            retry = !failure.Definitive && analysis.Attempts < MaxAttempts;
            if (retry) analysis.RetryLater(message);
            else analysis.Fail(message, clock.GetUtcNow());
            try
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (ConcurrentChangeException) when (attempt < MaxRetries)
            {
                if (!await analyses.DiscardChangesAsync(analysis, cancellationToken)) analysis = null;
            }
        }

        logger.LogWarning("Vídeo {Video} ({Label}): {Worker} no pudo analizarlo{Retry}: {Reason}", analysis.VideoId, label, caller.WorkerId,
            retry ? " (vuelve a la cola)" : "", message);
        await jobs.FinishedAsync(failure.JobRunId, false, retry ? $"{label}: falló (se vuelve a intentar)." : $"{label}: no se pudo analizar.", message, CancellationToken.None);
        return new AnalyzerAck(true);
    }

    // El trabajador se para a medias (apagado, Ctrl+C): vuelve a la cola sin contar el intento; si estaba en pausa, sigue en
    // pausa para empezar de nuevo cuando se reanude.
    public async Task<AnalyzerAck> ReleaseAsync(AnalyzerCaller caller, Guid analysisId, AnalyzerRelease release, CancellationToken cancellationToken)
    {
        var analysis = await analyses.GetByIdAsync(analysisId, cancellationToken);
        var label = await LabelAsync(analysis, cancellationToken);
        for (var attempt = 0; ; attempt++)
        {
            if (analysis is null || !Ours(analysis, caller))
            {
                await StoppedAsync(analysisId, label, release.JobRunId);
                return new AnalyzerAck(false);
            }

            analysis.Requeue();
            try
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (ConcurrentChangeException) when (attempt < MaxRetries)
            {
                if (!await analyses.DiscardChangesAsync(analysis, cancellationToken)) analysis = null;
            }
        }

        logger.LogInformation("Vídeo {Video} ({Label}): {Worker} se ha parado a medias; vuelve a la cola", analysis.VideoId, label, caller.WorkerId);
        await jobs.FinishedAsync(release.JobRunId, false, $"{label}: análisis interrumpido.", null, CancellationToken.None);
        return new AnalyzerAck(true);
    }

    // De los vídeos de los que el trabajador guarda copia, los que ya no existen: borra la copia y su carpeta de salida.
    public async Task<AnalyzerGoneResponse> GoneAsync(AnalyzerGoneRequest request, CancellationToken cancellationToken)
    {
        var ids = (request.VideoIds ?? []).Distinct().ToList();
        if (ids.Count > AnalyzerProtocol.MaxGoneIds)
            throw Invalid(nameof(request.VideoIds), $"Como mucho {AnalyzerProtocol.MaxGoneIds} vídeos por consulta.");

        var gone = new List<Guid>();
        foreach (var id in ids)
            if (await videos.GetByIdAsync(id, cancellationToken) is not { IsDeleted: false })
                gone.Add(id);
        return new AnalyzerGoneResponse(gone);
    }

    // El archivo del vídeo para el trabajador que tiene su análisis, con el enlace firmado vigente; null si no (el enlace
    // no vale o caducó, el vídeo ya no está o su análisis no es de quien lo pide).
    public async Task<AnalyzerVideoDownload?> OpenVideoAsync(AnalyzerCaller caller, Guid videoId, long expires, string? signature, CancellationToken cancellationToken)
    {
        if (!links.IsValid(videoId, expires, signature, clock.GetUtcNow())) return null;

        var video = await videos.GetByIdAsync(videoId, cancellationToken);
        if (video is null || video.IsDeleted) return null;
        if (await analyses.GetByVideoAsync(videoId, cancellationToken) is not { } analysis || !Ours(analysis, caller)) return null;

        var contentType = string.IsNullOrWhiteSpace(video.ContentType) ? "video/mp4" : video.ContentType;
        try
        {
            // En R2 el archivo no pasa por este servicio: el trabajador se lo baja del almacén con un enlace firmado, que
            // también admite rangos (y uno nuevo en cada reintento, así que reanuda aunque el anterior haya caducado).
            if (await storage.DirectLinkAsync(video.StorageKey, new VideoLink(contentType, null), cancellationToken) is { } link)
                return new AnalyzerVideoDownload(null, contentType, link);
            return new AnalyzerVideoDownload(await storage.OpenReadAsync(video.StorageKey, cancellationToken), contentType);
        }
        catch (FileNotFoundException)
        {
            logger.LogWarning("Vídeo {Video}: el archivo no está en el almacenamiento y el trabajador no lo puede bajar", videoId);
            return null;
        }
    }

    // Devuelve a la cola (o da por fallidos, si ya no quedan intentos) los análisis «en marcha» de un trabajador que ya no
    // está: los de latido caducado y, en el primer latido de un proceso, los de otro proceso del mismo trabajador en el
    // mismo equipo (Start-Analyzer.ps1 no deja dos a la vez, así que ese murió). Los de quien llama nunca: tras un corte de
    // la red sigue con lo suyo al volver.
    internal async Task<int> RecoverAsync(AnalyzerCaller caller, bool fresh, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var lost = (await analyses.GetRunningAsync(cancellationToken))
            .Where(a => a.WorkerId != caller.WorkerId
                && (a.LeaseExpired(now, Lease) || (fresh && a.WorkerId?.StartsWith(caller.MachinePrefix, StringComparison.OrdinalIgnoreCase) == true)))
            .ToList();
        if (lost.Count == 0) return 0;

        foreach (var analysis in lost)
        {
            logger.LogWarning("Vídeo {Video}: el trabajador {Worker} dejó de dar señales a medias del análisis", analysis.VideoId, analysis.WorkerId ?? "desconocido");
            analysis.Recover(MaxAttempts, now);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return lost.Count;
        }
        catch (ConcurrentChangeException)
        {
            // Alguna cambió a la vez (una pausa, una cancelación): se mira otra vez en el próximo latido.
            foreach (var analysis in lost) await analyses.DiscardChangesAsync(analysis, CancellationToken.None);
            return 0;
        }
    }

    private static readonly JsonSerializerOptions LiveJsonOptions = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    internal static string LiveJson(VideoAnalysisLive live) => JsonSerializer.Serialize(live, LiveJsonOptions);

    internal static VideoAnalysisLive? ReadLive(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<VideoAnalysisLive>(json, LiveJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool Ours(MatchVideoAnalysis analysis, AnalyzerCaller caller) => analysis.IsWorking && analysis.WorkerId == caller.WorkerId;

    private static AnalyzerCommand CommandFor(MatchVideoAnalysis analysis) =>
        analysis.Status == VideoAnalysisStatus.Paused ? AnalyzerCommand.Pause : AnalyzerCommand.Continue;

    private async Task StoppedAsync(Guid analysisId, string label, Guid? runId)
    {
        logger.LogInformation("Análisis {Analysis} ({Label}): el trabajador lo da por terminado, pero ya no era suyo (cancelado, vídeo eliminado u otro trabajador)", analysisId, label);
        await jobs.FinishedAsync(runId, false, $"{label}: análisis detenido (cancelado o el vídeo cambió mientras se analizaba).", null, CancellationToken.None);
    }

    // La propuesta tal como la deja el analizador, compacta y de una versión que esta app entiende.
    private static string ValidProposal(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw Invalid(nameof(AnalyzerResult.ProposalJson), "Falta la propuesta del análisis.");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var number)
                ? number
                : (int?)null;
            if (version is not { } known || !AnalyzerProtocol.ProposalVersions.Contains(known))
                throw Invalid(nameof(AnalyzerResult.ProposalJson),
                    $"La propuesta es de la versión {version?.ToString(CultureInfo.InvariantCulture) ?? "desconocida"} y esta app solo entiende la "
                    + $"{string.Join(", ", AnalyzerProtocol.ProposalVersions.Order())}: actualiza la app o el analizador para que vayan a la par.");
            return JsonSerializer.Serialize(root);
        }
        catch (JsonException)
        {
            throw Invalid(nameof(AnalyzerResult.ProposalJson), "La propuesta no es un JSON que se pueda leer.");
        }
    }

    private static IReadOnlyList<VideoAnalysisModel> ValidModels(IReadOnlyList<VideoAnalysisModel>? models)
    {
        var list = models ?? [];
        if (list.Count > VideoAnalysisModel.MaxModels)
            throw Invalid(nameof(AnalyzerResult.Models), $"Como mucho {VideoAnalysisModel.MaxModels} modelos.");
        return list
            .Select(m => new VideoAnalysisModel(Clean(m.Role) ?? "modelo", Clean(m.Model) ?? "desconocido", Clean(m.Training), Clean(m.Engine), Clean(m.Fingerprint)))
            .ToList();

        static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : Truncate(text.Trim(), VideoAnalysisModel.MaxTextLength);
    }

    private static IReadOnlyList<AnalyzerCrop> ValidCrops(IReadOnlyList<AnalyzerCrop>? crops)
    {
        var list = crops ?? [];
        if (list.Count > AnalyzerProtocol.MaxCrops)
            throw Invalid(nameof(AnalyzerResult.Crops), $"Como mucho {AnalyzerProtocol.MaxCrops} recortes.");
        if (list.Any(c => c.Tracklet < 0 || c.Content is not { Length: > 0 and <= AnalyzerProtocol.MaxCropBytes }))
            throw Invalid(nameof(AnalyzerResult.Crops), $"Cada recorte tiene que traer su jugador y su imagen (hasta {AnalyzerProtocol.MaxCropBytes / 1024} KB).");
        if (list.Sum(c => (long)c.Content.Length) > AnalyzerProtocol.MaxCropsTotalBytes)
            throw Invalid(nameof(AnalyzerResult.Crops), $"Los recortes juntos no pueden pasar de {AnalyzerProtocol.MaxCropsTotalBytes / (1024 * 1024)} MB.");
        return list.GroupBy(c => c.Tracklet).Select(g => g.First()).ToList();
    }

    // La carpeta de salida queda apuntada tal como la nombra el trabajador (relativa a la suya); si no dice nada razonable,
    // la de siempre.
    private static string OutputPath(string? path, Guid videoId) =>
        path is { Length: > 0 and <= 200 } && path.All(c => !char.IsControl(c)) ? path.Trim() : $"analysis/{videoId:N}";

    private static ValidationException Invalid(string field, string message) => new([new ValidationFailure(field, message)]);

    private static string Truncate(string text, int length) => text.Length > length ? text[..length] : text;

    private async Task TrySaveAsync()
    {
        try
        {
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "No se pudo guardar el estado del análisis");
        }
    }

    private async Task<string> LabelAsync(MatchVideoAnalysis? analysis, CancellationToken cancellationToken)
    {
        if (analysis is null) return "Vídeo eliminado";
        var video = await videos.GetByIdAsync(analysis.VideoId, cancellationToken);
        return video is null ? "Vídeo eliminado" : (await LabelAsync(video, cancellationToken)).Label;
    }

    private async Task<(string Label, Match? Match, Team? Home, Team? Away)> LabelAsync(MatchVideo video, CancellationToken cancellationToken)
    {
        var part = video.Part switch
        {
            VideoPart.FirstHalf => "1ª parte",
            VideoPart.SecondHalf => "2ª parte",
            _ => "partido completo",
        };
        var match = await matches.GetByIdAsync(video.MatchId, cancellationToken);
        if (match is null) return ($"{video.Title} ({part})", null, null, null);

        var byId = (await teams.GetByIdsAsync([match.HomeTeamId, match.AwayTeamId], cancellationToken)).ToDictionary(t => t.Id);
        var home = byId.GetValueOrDefault(match.HomeTeamId);
        var away = byId.GetValueOrDefault(match.AwayTeamId);
        return ($"{home?.Name ?? "Local"} - {away?.Name ?? "Visitante"} ({part})", match, home, away);
    }

    // El campo es el del equipo local, que es donde se juega: sus medidas las apunta su club en la ficha del equipo.
    private async Task<AnalysisContext> ContextAsync(MatchVideo video, CancellationToken cancellationToken)
    {
        var (label, match, home, away) = await LabelAsync(video, cancellationToken);
        if (match is null) return new AnalysisContext(label, "Nuestro equipo", "Rival", null, null, null);

        var ours = video.TeamId == match.AwayTeamId ? away : home;
        var rival = video.TeamId == match.AwayTeamId ? home : away;
        return new AnalysisContext(
            label,
            ours?.Name ?? "Nuestro equipo",
            rival?.Name ?? "Rival",
            home?.Profile.HasPitch == true ? home.Profile.PitchLengthM : null,
            home?.Profile.HasPitch == true ? home.Profile.PitchWidthM : null,
            Roster(await sheets.GetByMatchAsync(match.Id, cancellationToken), video.Part));
    }

    // Del acta oficial (también la provisional, que ya trae las alineaciones), los que jugaron con dorsal: el analizador
    // solo da por bueno un número que esté aquí y en sus minutos. Cada parte dura la mitad de lo que jugó quien lo jugó
    // todo (90 → 45; en categorías con partes más cortas, menos).
    internal static VideoAnalysisRoster? Roster(OfficialMatchSheet? sheet, VideoPart part)
    {
        if (sheet is null || !sheet.HasLineups) return null;
        var full = sheet.Lines.Where(l => l.Played).Select(l => l.MinutesPlayed).DefaultIfEmpty(0).Max();
        var half = full >= 40 ? (int)Math.Round(full / 2.0) : 45;
        var teams = new[] { MatchSide.Home, MatchSide.Away }
            .Select(side => new VideoAnalysisRosterTeam(
                side,
                side == MatchSide.Home ? sheet.HomeTeamName : sheet.AwayTeamName,
                sheet.LinesOf(side)
                    .Where(l => l.Played && l.ShirtNumber is not null)
                    .GroupBy(l => l.ShirtNumber!.Value)
                    .Select(g => g.First())
                    .OrderBy(l => l.ShirtNumber)
                    .Select(l => new VideoAnalysisRosterPlayer(l.ShirtNumber!.Value, l.FullName, l.Started, l.Started ? null : l.MinuteIn, l.MinuteOut, l.Goals + l.PenaltyGoals))
                    .ToList()))
            .Where(t => t.Players.Count > 0)
            .ToList();
        if (teams.Count == 0) return null;

        // La provisional no trae marcador (y le pueden faltar goles): solo la cerrada dice cuántos hubo.
        if (sheet is not { IsAvailable: true, HomeGoals: { } homeGoals, AwayGoals: { } awayGoals })
            return new VideoAnalysisRoster(part, half, teams);
        var goals = sheet.Events
            .Where(e => e.Type is OfficialEventType.Goal or OfficialEventType.PenaltyGoal or OfficialEventType.OwnGoal)
            .OrderBy(e => e.Order)
            .Select(e => new VideoAnalysisGoal(
                e.Type == OfficialEventType.OwnGoal ? (e.Side == MatchSide.Home ? MatchSide.Away : MatchSide.Home) : e.Side,
                e.Minute,
                e.ExtraMinute ?? 0))
            .ToList();
        return new VideoAnalysisRoster(part, half, teams, new VideoAnalysisScore(homeGoals, awayGoals), goals);
    }

    private sealed record AnalysisContext(string Label, string OurTeam, string RivalTeam, decimal? PitchLengthM, decimal? PitchWidthM, VideoAnalysisRoster? Roster);
}

// El archivo que baja el trabajador (con rangos, para reanudar una descarga cortada) o, con los vídeos en R2, el enlace
// firmado del almacén adonde se le redirige (Content null).
public sealed record AnalyzerVideoDownload(Stream? Content, string ContentType, Uri? Redirect = null);
