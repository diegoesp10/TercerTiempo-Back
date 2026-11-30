using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Attendance;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class MatchAttendanceStore(AppDbContext db) : IMatchAttendanceStore
{
    private DbSet<MatchAttendance> Attendances => db.Set<MatchAttendance>();

    public Task<MatchAttendance?> GetAsync(Guid clubId, Guid matchId, CancellationToken cancellationToken = default) =>
        Attendances.FirstOrDefaultAsync(a => a.ClubId == clubId && a.MatchId == matchId, cancellationToken);

    public async Task<IReadOnlyList<MatchAttendance>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        await Attendances.Where(a => a.ClubId == clubId).AsSplitQuery().ToListAsync(cancellationToken);

    public void Add(MatchAttendance attendance) => Attendances.Add(attendance);

    public void Remove(MatchAttendance attendance) => Attendances.Remove(attendance);
}
