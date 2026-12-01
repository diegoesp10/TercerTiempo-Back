using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Application.OfficialSheets;
using TercerTiempo.Application.Sync;
using TercerTiempo.Application.Teams;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Admin;

public sealed record LiveDownloadsDto(
    SyncLiveDto Football,
    SheetQueueDto Sheets,
    DateTimeOffset GeneratedAt,
    [property: Description("Todos los trabajos en segundo plano (también ligas y actas) con su estado, su avance y lo último que han tocado.")]
    IReadOnlyList<JobLiveDto> Jobs);

public sealed record SheetQueueDto(
    int Pending,
    int Downloading,
    int Done,
    int Missing,
    int Failed,
    [property: Description("Las descargas de la federación esperan hasta entonces (descanso, sesión cortada, bloqueo o tope de peticiones).")]
    DateTimeOffset? PausedUntil,
    [property: Description("Por qué: rest (descanso entre tandas), session (la web cerró la sesión; no es un bloqueo), blocked (bloqueo), error (la web falla), hour o day (tope de peticiones).")]
    string? PauseKind,
    string? PauseReason,
    int HourRequests,
    int MaxPerHour,
    int DayRequests,
    [property: Description("Tope de peticiones al día; 0 = sin tope.")]
    int MaxPerDay,
    DateTimeOffset? NextRequestAt,
    int BurstRequests,
    int? MaxPerBurst,
    [property: Description("Peticiones que faltan para las actas en cola (una por acta y una por jornada que no esté en caché).")]
    int RequestsNeeded,
    [property: Description("Cuándo terminaría la cola al ritmo que permiten los límites de la federación (aproximado).")]
    DateTimeOffset? EstimatedFinishAt,
    IReadOnlyList<SheetQueueItemDto> Items,
    [property: Description("Actas guardadas que el árbitro aún no ha cerrado (estado provisional): la app las vuelve a pedir hasta que se cierran.")]
    int Provisional = 0);

public sealed record SheetQueueItemDto(
    Guid MatchId,
    [property: Description("pending, downloading, done, provisional (guardada sin cerrar por el árbitro), missing o failed; las terminadas, según cómo está ahora el acta guardada.")]
    string Status,
    string Competition,
    int Matchday,
    DateTimeOffset KickoffAt,
    SyncTeamRefDto Home,
    SyncTeamRefDto Away,
    int? HomeGoals,
    int? AwayGoals,
    string? Detail,
    int Attempts,
    DateTimeOffset RequestedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    [property: Description("Solo en provisional: la última vez que se pidió el acta a la federación.")]
    DateTimeOffset? SheetCheckedAt = null,
    [property: Description("Solo en provisional: desde cuándo toca volver a pedirla (última consulta + 6 h).")]
    DateTimeOffset? SheetNextCheckAt = null);

public sealed record GetLiveDownloadsQuery : IQuery<LiveDownloadsDto>;

internal sealed class GetLiveDownloadsHandler(
    ISyncProgress progress,
    ISheetDownloadStore downloads,
    IMatchStore matches,
    ITeamStore teams,
    ICompetitionStore competitions,
    IOfficialSheetQueue queue,
    IJobsMonitor monitor,
    IOfficialSheetStore sheetStore,
    TimeProvider clock) : IQueryHandler<GetLiveDownloadsQuery, LiveDownloadsDto>
{
    private const string Federation = "asturfutbol";
    private const int ItemsShown = 600;
    private static readonly TimeSpan DefaultSpacing = TimeSpan.FromSeconds(30);

    public async Task<LiveDownloadsDto> Handle(GetLiveDownloadsQuery query, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        // Cada fila terminada, con el estado de su acta tal como está ahora (la sin cerrar puede haberse cerrado en la
        // pasada en segundo plano, fuera de esta cola).
        var stored = await downloads.GetAllAsync(cancellationToken);
        var states = (await sheetStore.GetStoredStatesAsync(stored.Select(r => r.MatchId), cancellationToken)).ToDictionary(s => s.MatchId);
        var rows = stored.Select(r => Current(r, states.GetValueOrDefault(r.MatchId))).ToList();

        var shown = rows
            .OrderBy(r => r.Status switch { SheetDownloadStatus.Downloading => 0, SheetDownloadStatus.Pending => 1, _ => 2 })
            .ThenBy(r => r.Status == SheetDownloadStatus.Pending ? r.Sequence : 0)
            .ThenByDescending(r => r.FinishedAt)
            .Take(ItemsShown)
            .ToList();

        var byId = (await matches.GetByIdsAsync(rows.Select(r => r.MatchId), cancellationToken)).ToDictionary(m => m.Id);
        var teamById = (await teams.GetByIdsAsync(byId.Values.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct(), cancellationToken))
            .ToDictionary(t => t.Id);
        var competitionBySeason = (await competitions.GetAllAsync(cancellationToken))
            .SelectMany(c => c.Seasons.Select(s => (s.Id, c.Name)))
            .ToDictionary(x => x.Id, x => x.Name);

        SyncTeamRefDto Ref(Guid id) => teamById.TryGetValue(id, out var team)
            ? new SyncTeamRefDto(team.Id, team.Name, team.CrestLink())
            : new SyncTeamRefDto(id, "Equipo", null);

        var items = shown
            .Where(r => byId.ContainsKey(r.MatchId))
            .Select(r =>
            {
                var match = byId[r.MatchId];
                var open = r.Status == SheetDownloadStatus.Provisional && states.TryGetValue(r.MatchId, out var sheet) ? sheet : null;
                return new SheetQueueItemDto(
                    match.Id, r.Status, competitionBySeason.GetValueOrDefault(match.SeasonId, "Liga"), match.Matchday, match.KickoffAt,
                    Ref(match.HomeTeamId), Ref(match.AwayTeamId), match.Score?.Home, match.Score?.Away,
                    r.Detail, r.Attempts, r.RequestedAt, r.StartedAt, r.FinishedAt,
                    open?.CheckedAt, open is null ? null : OfficialSheetMapper.NextCheck(open.CheckedAt));
            })
            .ToList();

        var source = await monitor.SourceAsync(Federation, cancellationToken);
        var pause = FederationPause.From(source, queue.PausedUntil, now);
        var pausedUntil = pause?.Until;
        var maxHour = source?.MaxPerHour ?? 20;
        var maxDay = source is null ? 60 : source.MaxPerDay ?? 0;
        var pending = rows.Where(r => r.Status is SheetDownloadStatus.Pending or SheetDownloadStatus.Downloading).ToList();

        // Una petición por acta y otra por cada jornada distinta (la página de la jornada se guarda un día en caché).
        var needed = pending.Count + pending
            .Select(r => byId.GetValueOrDefault(r.MatchId))
            .Where(m => m is not null)
            .Select(m => (m!.SeasonId, m.Matchday))
            .Distinct()
            .Count();

        var estimated = needed == 0 ? (DateTimeOffset?)null : EstimateFinish(
            needed, now, pausedUntil, source?.NextRequestAt, source?.HourRequests ?? 0, maxHour, source?.DayRequests ?? 0, maxDay,
            source?.MaxPerBurst ?? 0, source?.BurstRestMinutes ?? 0,
            source?.RequestDelayMs is > 0 and var ms ? TimeSpan.FromMilliseconds(ms) : null);

        var sheets = new SheetQueueDto(
            rows.Count(r => r.Status == SheetDownloadStatus.Pending),
            rows.Count(r => r.Status == SheetDownloadStatus.Downloading),
            rows.Count(r => r.Status == SheetDownloadStatus.Done),
            rows.Count(r => r.Status == SheetDownloadStatus.Missing),
            rows.Count(r => r.Status == SheetDownloadStatus.Failed),
            pausedUntil,
            pause?.Kind,
            pause?.Reason,
            source?.HourRequests ?? 0, maxHour, source?.DayRequests ?? 0, maxDay,
            source?.NextRequestAt,
            source?.BurstRequests ?? 0,
            source?.MaxPerBurst,
            needed,
            estimated,
            items,
            rows.Count(r => r.Status == SheetDownloadStatus.Provisional));

        return new LiveDownloadsDto(progress.Live(), sheets, now, await monitor.LiveAsync(cancellationToken));
    }

    // La fila con el estado que toca enseñar; si cambia por el acta guardada, también su detalle (el de la descarga ya no
    // vale).
    internal static SheetDownloadRow Current(SheetDownloadRow row, OfficialSheetState? sheet)
    {
        var status = SheetDownloadStatus.Effective(row.Status, sheet?.Status);
        if (status == row.Status) return row;
        return row with
        {
            Status = status,
            Detail = status == SheetDownloadStatus.Provisional ? SheetDownloadStatus.ProvisionalDetail
                : row.Status == SheetDownloadStatus.Provisional ? "El árbitro ha cerrado el acta: guardada con sus goles, cambios y tarjetas"
                : "Guardada después, en la pasada en segundo plano",
        };
    }

    // Recorre las horas que vienen gastando lo que permiten los topes por hora y por día (en UTC, como los contadores).
    // Con tandas, cada hora rinde lo que cabe en tandas de maxBurst separadas por su descanso.
    internal static DateTimeOffset? EstimateFinish(
        int requests, DateTimeOffset now, DateTimeOffset? pausedUntil, DateTimeOffset? nextRequestAt,
        int hourUsed, int maxHour, int dayUsed, int maxDay, int maxBurst = 0, int restMinutes = 0, TimeSpan? spacing = null)
    {
        if (maxHour <= 0) return null;
        if (maxDay <= 0) maxDay = int.MaxValue;
        var step = spacing ?? DefaultSpacing;

        var at = now;
        if (pausedUntil > at) { at = pausedUntil.Value; hourUsed = 0; dayUsed = 0; }
        if (nextRequestAt > at) at = nextRequestAt.Value;

        var perHour = Math.Min(maxHour, (int)(TimeSpan.FromHours(1) / step));
        if (maxBurst > 0)
        {
            var cycle = step * maxBurst + TimeSpan.FromMinutes(Math.Max(1, restMinutes));
            perHour = Math.Min(perHour, Math.Max(1, (int)(maxBurst * (TimeSpan.FromHours(1) / cycle))));
        }
        for (var guard = 0; guard < 24 * 400; guard++)
        {
            var hourStart = new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, 0, 0, TimeSpan.Zero);
            var allowed = Math.Min(perHour - hourUsed, maxDay - dayUsed);
            if (allowed > 0)
            {
                var taken = Math.Min(allowed, requests);
                var available = (int)((hourStart.AddHours(1) - at) / step);
                taken = Math.Min(taken, Math.Max(1, available));
                requests -= taken;
                hourUsed += taken;
                dayUsed += taken;
                if (requests <= 0) return at + step * taken;
            }

            var next = dayUsed >= maxDay ? new DateTimeOffset(at.Year, at.Month, at.Day, 0, 0, 0, TimeSpan.Zero).AddDays(1) : hourStart.AddHours(1);
            if (next.Date != at.Date) dayUsed = 0;
            hourUsed = 0;
            at = next;
        }
        return null;
    }
}
