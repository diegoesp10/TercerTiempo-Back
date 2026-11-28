using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Passes;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class ClubPayoutAccountStore(AppDbContext db) : IClubPayoutAccountStore
{
    public Task<ClubPayoutAccount?> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        db.ClubPayoutAccounts.FirstOrDefaultAsync(a => a.ClubId == clubId, cancellationToken);

    public async Task<IReadOnlyList<ClubPayoutAccount>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await db.ClubPayoutAccounts.ToListAsync(cancellationToken);

    public void Add(ClubPayoutAccount account) => db.ClubPayoutAccounts.Add(account);
}

internal sealed class ClubPayoutStore(AppDbContext db) : IClubPayoutStore
{
    public async Task<IReadOnlyList<ClubPayout>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        await db.ClubPayouts.Where(p => p.ClubId == clubId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ClubPayout>> GetOpenAsync(CancellationToken cancellationToken = default) =>
        await db.ClubPayouts
            .Where(p => p.Status == ClubPayoutStatus.Requested || p.Status == ClubPayoutStatus.InTransit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ClubPayout>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.ClubPayouts.AsNoTracking().Where(p => list.Contains(p.Id)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ClubPayout>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await db.ClubPayouts.AsNoTracking().ToListAsync(cancellationToken);

    public void Add(ClubPayout payout) => db.ClubPayouts.Add(payout);
}

internal sealed class PassTransactionStore(AppDbContext db) : IPassTransactionStore
{
    public async Task<IReadOnlyList<PassTransaction>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        await db.PassTransactions.AsNoTracking().Where(t => t.ClubId == clubId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PassTransaction>> GetInRangeAsync(PassHistoryFilter filter, CancellationToken cancellationToken = default)
    {
        var query = db.PassTransactions.AsNoTracking();
        if (filter.ClubId is { } clubId) query = query.Where(t => t.ClubId == clubId);
        if (filter.From is { } from) query = query.Where(t => t.OccurredAt >= from);
        if (filter.Until is { } until) query = query.Where(t => t.OccurredAt < until);
        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PassLedgerLine>> GetLinesAsync(IEnumerable<Guid> clubIds, CancellationToken cancellationToken = default)
    {
        var list = clubIds.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.PassTransactions.AsNoTracking()
            .Where(t => list.Contains(t.ClubId))
            .Select(t => new PassLedgerLine(t.Id, t.ClubId, t.OccurredAt, t.Kind, t.ClubCents))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> GetBalancesAsync(CancellationToken cancellationToken = default) =>
        await db.PassTransactions.AsNoTracking()
            .GroupBy(t => t.ClubId)
            .Select(g => new { ClubId = g.Key, Balance = g.Sum(t => t.ClubCents) })
            .ToDictionaryAsync(x => x.ClubId, x => x.Balance, cancellationToken);

    public void Add(PassTransaction transaction) => db.PassTransactions.Add(transaction);
}
