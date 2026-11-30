using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Follows;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class FollowStore(AppDbContext db) : IFollowStore
{
    public Task<Follow?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Follows.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Follow>> GetByOwnerAsync(FollowOwner owner, CancellationToken cancellationToken = default) =>
        owner switch
        {
            { PlayerId: { } playerId } => await db.Follows.Where(f => f.PlayerId == playerId).OrderBy(f => f.CreatedAt).ToListAsync(cancellationToken),
            { CoachId: { } coachId } => await db.Follows.Where(f => f.CoachId == coachId).OrderBy(f => f.CreatedAt).ToListAsync(cancellationToken),
            _ => [],
        };

    public void Add(Follow follow) => db.Follows.Add(follow);

    public void Remove(Follow follow) => db.Follows.Remove(follow);
}
