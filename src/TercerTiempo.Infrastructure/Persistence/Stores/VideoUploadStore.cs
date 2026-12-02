using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class VideoUploadStore(AppDbContext db) : IVideoUploadStore
{
    public Task<VideoUploadSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.VideoUploads.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<VideoUploadSession>> GetByOwnerAsync(Guid? coachId, Guid? clubId, CancellationToken cancellationToken = default) =>
        await db.VideoUploads.Where(s => (coachId != null && s.CoachId == coachId) || (clubId != null && s.ClubId == clubId)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<VideoUploadSession>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await db.VideoUploads.ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OpenVideoUpload>> GetOpenByTeamsAsync(
        IReadOnlyCollection<Guid>? teamIds, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var squads = db.Squads.AsNoTracking();
        if (teamIds is not null)
        {
            var list = teamIds.Distinct().ToList();
            if (list.Count == 0) return [];
            squads = squads.Where(q => list.Contains(q.TeamId));
        }
        var rows = await db.VideoUploads.AsNoTracking()
            .Where(s => s.ExpiresAt >= now)
            .Join(squads, s => s.SquadId, q => q.Id, (s, q) => new { Session = s, q.TeamId })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new OpenVideoUpload(r.Session, r.TeamId)).ToList();
    }

    public void Add(VideoUploadSession session) => db.VideoUploads.Add(session);

    public void Remove(VideoUploadSession session) => db.VideoUploads.Remove(session);
}
