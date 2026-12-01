using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class MatchVideoViewStore(AppDbContext db) : IMatchVideoViewStore
{
    public Task<MatchVideoView?> GetAsync(Guid videoId, Guid userId, CancellationToken cancellationToken = default) =>
        db.MatchVideoViews.FirstOrDefaultAsync(v => v.VideoId == videoId && v.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<MatchVideoView>> GetByVideoAsync(Guid videoId, CancellationToken cancellationToken = default) =>
        await db.MatchVideoViews.Where(v => v.VideoId == videoId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, int>> CountByVideosAsync(IReadOnlyCollection<Guid> videoIds, CancellationToken cancellationToken = default)
    {
        var ids = videoIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, int>();
        return await db.MatchVideoViews.AsNoTracking()
            .Where(v => ids.Contains(v.VideoId))
            .GroupBy(v => v.VideoId)
            .Select(g => new { VideoId = g.Key, Views = g.Count() })
            .ToDictionaryAsync(x => x.VideoId, x => x.Views, cancellationToken);
    }

    public void Add(MatchVideoView view) => db.MatchVideoViews.Add(view);

    public void Remove(MatchVideoView view) => db.MatchVideoViews.Remove(view);
}
