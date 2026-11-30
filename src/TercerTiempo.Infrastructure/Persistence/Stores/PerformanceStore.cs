using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Performances;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class PerformanceStore(AppDbContext db) : IPerformanceStore
{
    public Task<PlayerMatchPerformance?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Performances.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PlayerMatchPerformance>> GetBySquadPlayerAsync(Guid squadPlayerId, CancellationToken cancellationToken = default) =>
        await db.Performances
            .Where(p => p.SquadPlayerId == squadPlayerId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PlayerMatchPerformance>> GetBySquadAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        await db.Performances
            .Where(p => p.SquadId == squadId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, int>> CountBySquadPerMatchAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        await db.Performances.AsNoTracking()
            .Where(p => p.SquadId == squadId)
            .GroupBy(p => p.MatchId)
            .Select(g => new { MatchId = g.Key, Lines = g.Count() })
            .ToDictionaryAsync(x => x.MatchId, x => x.Lines, cancellationToken);

    public async Task<IReadOnlyList<PlayerMatchPerformance>> GetBySquadAndMatchAsync(Guid squadId, Guid matchId, CancellationToken cancellationToken = default) =>
        await db.Performances
            .Where(p => p.SquadId == squadId && p.MatchId == matchId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PlayerMatchPerformance>> GetByMatchAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        await db.Performances
            .Where(p => p.MatchId == matchId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PlayerMatchPerformance>> GetBySeasonAsync(Guid seasonId, CancellationToken cancellationToken = default) =>
        await db.Performances
            .Where(p => p.SeasonId == seasonId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PlayerSeasonTotals>> GetComparableTotalsBySeasonAsync(Guid seasonId, Guid ownSquadId, CancellationToken cancellationToken = default) =>
        await db.Performances.AsNoTracking()
            .Where(p => p.SeasonId == seasonId)
            .Where(p => db.Squads.Any(s => s.Id == p.SquadId && s.SeasonId == seasonId
                && (s.Id == ownSquadId || s.Visibility == Domain.Squads.SquadVisibility.Public)))
            .GroupBy(p => p.SquadPlayerId)
            .Select(g => new PlayerSeasonTotals(g.Key, g.Sum(p => p.MinutesPlayed), g.Sum(p => p.Goals), g.Sum(p => p.Assists), g.Average(p => p.Rating)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PlayerSeasonDetailTotals>> GetComparableDetailTotalsBySeasonAsync(Guid seasonId, Guid ownSquadId, CancellationToken cancellationToken = default) =>
        await db.Performances.AsNoTracking()
            .Where(p => p.SeasonId == seasonId)
            .Where(p => db.Squads.Any(s => s.Id == p.SquadId && s.SeasonId == seasonId
                && (s.Id == ownSquadId || s.Visibility == Domain.Squads.SquadVisibility.Public)))
            .GroupBy(p => new { p.SquadPlayerId, p.SquadId })
            .Select(g => new PlayerSeasonDetailTotals(
                g.Key.SquadPlayerId,
                g.Key.SquadId,
                g.Count(p => p.MinutesPlayed > 0),
                g.Sum(p => p.MinutesPlayed),
                g.Sum(p => p.Goals),
                g.Sum(p => p.Assists),
                g.Sum(p => p.Shots),
                g.Sum(p => p.ShotsOnTarget),
                g.Sum(p => p.KeyPasses),
                g.Sum(p => p.Tackles),
                g.Sum(p => p.Interceptions),
                g.Sum(p => p.Saves),
                g.Sum(p => p.Clearances),
                g.Sum(p => p.Recoveries),
                g.Sum(p => p.PassesCompleted),
                g.Sum(p => p.PassesAttempted),
                g.Sum(p => p.GoalsConcededOnPitch ?? 0),
                g.Sum(p => p.GoalsConcededOnPitch != null ? p.MinutesPlayed : 0),
                g.Average(p => p.Rating)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PlayerMatchPerformance>> GetWithoutRatingAsync(CancellationToken cancellationToken = default) =>
        await db.Performances
            .Where(p => p.Rating == null && p.MinutesPlayed > 0)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PlayerMatchPerformance>> GetWithOfficialSheetDataAsync(CancellationToken cancellationToken = default) =>
        await db.Performances
            .Where(p => p.GoalsConcededOnPitch != null
                || p.ShirtNumber != null
                || db.OfficialSheets.Any(s => s.MatchId == p.MatchId && s.Status == Domain.OfficialSheets.OfficialSheetStatus.Available))
            .ToListAsync(cancellationToken);

    public void Add(PlayerMatchPerformance performance) => db.Performances.Add(performance);

    public void Remove(PlayerMatchPerformance performance) => db.Performances.Remove(performance);
}
