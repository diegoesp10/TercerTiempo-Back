using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.OfficialSheets;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class OfficialSheetStore(AppDbContext db, IOptions<PublicSheetOptions> options) : IOfficialSheetStore
{
    public async Task<OfficialMatchSheet?> GetByMatchAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        await GetStoredByMatchAsync(matchId, cancellationToken) is { } sheet && options.Value.Allows(sheet.Provider) ? sheet : null;

    public async Task<IReadOnlyList<OfficialMatchSheet>> GetByMatchIdsAsync(IEnumerable<Guid> matchIds, CancellationToken cancellationToken = default) =>
        (await GetStoredByMatchIdsAsync(matchIds, cancellationToken)).Where(s => options.Value.Allows(s.Provider)).ToList();

    public Task<OfficialMatchSheet?> GetStoredByMatchAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        db.OfficialSheets.FirstOrDefaultAsync(s => s.MatchId == matchId, cancellationToken);

    public async Task<IReadOnlyList<OfficialMatchSheet>> GetStoredByMatchIdsAsync(IEnumerable<Guid> matchIds, CancellationToken cancellationToken = default)
    {
        var list = matchIds.Distinct().ToList();
        if (list.Count == 0) return [];

        return await db.OfficialSheets.Where(s => list.Contains(s.MatchId)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OfficialMatchSheet>> GetAvailableLinesByMatchIdsAsync(IEnumerable<Guid> matchIds, CancellationToken cancellationToken = default)
    {
        var list = matchIds.Distinct().ToList();
        if (list.Count == 0) return [];

        var found = await db.OfficialSheets.AsNoTracking()
            .IgnoreAutoIncludes()
            .Include(s => s.Lines)
            .Where(s => list.Contains(s.MatchId) && s.Status == OfficialSheetStatus.Available)
            .ToListAsync(cancellationToken);
        return found.Where(s => options.Value.Allows(s.Provider)).ToList();
    }

    public async Task<IReadOnlyList<OfficialSheetState>> GetStoredStatesAsync(IEnumerable<Guid> matchIds, CancellationToken cancellationToken = default)
    {
        var list = matchIds.Distinct().ToList();
        if (list.Count == 0) return [];

        return await db.OfficialSheets
            .Where(s => list.Contains(s.MatchId))
            .Select(s => new OfficialSheetState(s.MatchId, s.Status, s.CheckedAt, s.Provider))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlySet<Guid>> GetProvisionalMatchIdsAsync(IEnumerable<Guid> matchIds, CancellationToken cancellationToken = default)
    {
        var list = matchIds.Distinct().ToList();
        if (list.Count == 0) return new HashSet<Guid>();

        var found = await db.OfficialSheets.AsNoTracking()
            .Where(s => list.Contains(s.MatchId) && s.Status == OfficialSheetStatus.Provisional)
            .Select(s => new { s.MatchId, s.Provider })
            .ToListAsync(cancellationToken);
        return found.Where(s => options.Value.Allows(s.Provider)).Select(s => s.MatchId).ToHashSet();
    }

    public async Task<IReadOnlyList<OfficialMatchSheet>> GetWithoutStaffAsync(string provider, int take, CancellationToken cancellationToken = default) =>
        await db.OfficialSheets
            .IgnoreAutoIncludes()
            .Include(s => s.Staff)
            .Where(s => s.Provider == provider && s.StaffReadAt == null && s.Status != OfficialSheetStatus.Pending)
            .OrderByDescending(s => s.FetchedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OfficialMatchSheet>> GetStaffByMatchIdsAsync(IEnumerable<Guid> matchIds, CancellationToken cancellationToken = default)
    {
        var list = matchIds.Distinct().ToList();
        if (list.Count == 0) return [];

        var found = await db.OfficialSheets.AsNoTracking()
            .IgnoreAutoIncludes()
            .Include(s => s.Staff)
            .Where(s => list.Contains(s.MatchId) && s.Status != OfficialSheetStatus.Pending)
            .ToListAsync(cancellationToken);
        return found.Where(s => options.Value.Allows(s.Provider)).ToList();
    }

    public void Add(OfficialMatchSheet sheet) => db.OfficialSheets.Add(sheet);
}

internal sealed class MatchVideoStore(AppDbContext db) : IMatchVideoStore
{
    public Task<MatchVideo?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.MatchVideos.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);

    public async Task<IReadOnlyList<MatchVideo>> GetByMatchAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        await db.MatchVideos.Where(v => v.MatchId == matchId && v.DeletedAt == null).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchVideo>> GetBySquadsAsync(IEnumerable<Guid> squadIds, CancellationToken cancellationToken = default)
    {
        var list = squadIds.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.MatchVideos.Where(v => list.Contains(v.SquadId) && v.DeletedAt == null).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MatchVideo>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await db.MatchVideos.Where(v => v.DeletedAt == null).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchVideo>> GetByTeamsAsync(IReadOnlyCollection<Guid> teamIds, CancellationToken cancellationToken = default)
    {
        var list = teamIds.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.MatchVideos.AsNoTracking().Where(v => list.Contains(v.TeamId) && v.DeletedAt == null).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, long>> SizeByTeamAsync(IReadOnlyCollection<Guid>? teamIds, CancellationToken cancellationToken = default)
    {
        var query = db.MatchVideos.AsNoTracking().Where(v => v.DeletedAt == null);
        if (teamIds is not null)
        {
            var list = teamIds.Distinct().ToList();
            if (list.Count == 0) return new Dictionary<Guid, long>();
            query = query.Where(v => list.Contains(v.TeamId));
        }
        return await query
            .GroupBy(v => v.TeamId)
            .Select(g => new { TeamId = g.Key, Size = g.Sum(v => v.SizeBytes) })
            .ToDictionaryAsync(x => x.TeamId, x => x.Size, cancellationToken);
    }

    public void Add(MatchVideo video) => db.MatchVideos.Add(video);

    public Task<MatchVideo?> GetNextPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
        db.MatchVideos
            .Where(v => v.DeletedAt == null && v.Status == VideoStatus.Uploaded && v.ProcessingAttempts < maxAttempts)
            .OrderBy(v => v.UploadedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchVideo>> GetProcessingAsync(CancellationToken cancellationToken = default) =>
        await db.MatchVideos.Where(v => v.Status == VideoStatus.Processing).ToListAsync(cancellationToken);

    public Task<bool> IsDeletedAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.MatchVideos.AsNoTracking().AnyAsync(v => v.Id == id && v.DeletedAt != null, cancellationToken);

    public async Task<IReadOnlyList<MatchVideoProgress>> GetProgressAsync(Guid matchId, IReadOnlyCollection<Guid> videoIds, CancellationToken cancellationToken = default)
    {
        var ids = videoIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        return await db.MatchVideos.AsNoTracking()
            .Where(v => v.MatchId == matchId && v.DeletedAt == null && ids.Contains(v.Id))
            .Select(v => new MatchVideoProgress(v.Id, v.Status, v.ProcessingProgress))
            .ToListAsync(cancellationToken);
    }
}
