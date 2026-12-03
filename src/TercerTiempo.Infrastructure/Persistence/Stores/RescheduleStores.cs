using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Reschedules;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class MatchRescheduleStore(AppDbContext db) : IMatchRescheduleStore
{
    private static readonly RescheduleStatus[] Open = [RescheduleStatus.Negotiating, RescheduleStatus.Agreed];

    private DbSet<MatchReschedule> Reschedules => db.Set<MatchReschedule>();

    public Task<MatchReschedule?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Reschedules.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<MatchReschedule>> GetByMatchAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        await Reschedules.Where(r => r.MatchId == matchId).OrderByDescending(r => r.CreatedAt).AsSplitQuery().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchReschedule>> GetForTeamsAsync(
        IReadOnlyCollection<Guid> teamIds, DateTimeOffset closedAfter, CancellationToken cancellationToken = default) =>
        await Reschedules
            .Where(r => teamIds.Contains(r.RequestedByTeamId) || teamIds.Contains(r.RespondingTeamId))
            .Where(r => Open.Contains(r.Status) || r.ClosedAt > closedAfter)
            .OrderByDescending(r => r.UpdatedAt)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchReschedule>> GetOpenAsync(CancellationToken cancellationToken = default) =>
        await Reschedules.Where(r => Open.Contains(r.Status)).AsSplitQuery().ToListAsync(cancellationToken);

    public async Task<(int Count, int Entries, DateTimeOffset? LastUpdatedAt)> GetStampAsync(Guid matchId, CancellationToken cancellationToken = default)
    {
        var row = await Reschedules.AsNoTracking().IgnoreAutoIncludes()
            .Where(r => r.MatchId == matchId)
            .GroupBy(r => r.MatchId)
            .Select(g => new
            {
                Count = g.Count(),
                Entries = g.Sum(r => r.Entries.Count),
                Last = g.Max(r => (DateTimeOffset?)r.UpdatedAt),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? (0, 0, null) : (row.Count, row.Entries, row.Last);
    }

    public void Add(MatchReschedule reschedule) => Reschedules.Add(reschedule);
}

internal sealed class FederationContactStore(AppDbContext db) : IFederationContactStore
{
    private DbSet<FederationContact> Contacts => db.Set<FederationContact>();

    public Task<FederationContact?> GetByTerritoryAsync(Guid territoryId, CancellationToken cancellationToken = default) =>
        Contacts.FirstOrDefaultAsync(c => c.TerritoryId == territoryId, cancellationToken);

    public async Task<IReadOnlyList<FederationContact>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await Contacts.ToListAsync(cancellationToken);

    public void Add(FederationContact contact) => Contacts.Add(contact);

    public void Remove(FederationContact contact) => Contacts.Remove(contact);
}
