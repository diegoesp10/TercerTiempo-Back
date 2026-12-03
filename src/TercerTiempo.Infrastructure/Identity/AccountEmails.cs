using Microsoft.EntityFrameworkCore;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Infrastructure.Persistence;

namespace TercerTiempo.Infrastructure.Identity;

internal sealed class AccountEmails(AppDbContext db) : IAccountEmails
{
    public async Task<IReadOnlyDictionary<Guid, string>> GetAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0) return new Dictionary<Guid, string>();
        var ids = userIds.Distinct().ToList();
        var rows = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.ConfirmedAt != null && u.Email != null)
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => r.Email!);
    }
}
