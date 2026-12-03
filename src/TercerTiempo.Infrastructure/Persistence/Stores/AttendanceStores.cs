using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Attendance;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class MatchAttendanceStore(AppDbContext db) : IMatchAttendanceStore
{
    private DbSet<MatchAttendance> Attendances => db.Set<MatchAttendance>();

    private DbSet<MatchAttendanceEntry> Entries => db.Set<MatchAttendanceEntry>();

    public Task<MatchAttendance?> GetAsync(Guid clubId, Guid eventId, CancellationToken cancellationToken = default) =>
        Attendances.FirstOrDefaultAsync(a => a.ClubId == clubId && (a.MatchId == eventId || a.OwnMatchId == eventId), cancellationToken);

    public Task<MatchAttendance?> GetByDoorTokenAsync(string token, CancellationToken cancellationToken = default) =>
        Attendances.FirstOrDefaultAsync(a => a.DoorToken == token, cancellationToken);

    public async Task<IReadOnlyList<MatchAttendance>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        await Attendances.Where(a => a.ClubId == clubId).AsSplitQuery().ToListAsync(cancellationToken);

    // Dos consultas agrupadas para todas las taquillas a la vez: las cuentas por tipo de entrada (sin los deshechos) y lo
    // que hace falta para la huella (con ellos).
    public async Task<IReadOnlyDictionary<Guid, AttendanceEntryTotals>> EntryTotalsAsync(
        IReadOnlyCollection<Guid> attendanceIds, Guid? deviceId, CancellationToken cancellationToken = default)
    {
        if (attendanceIds.Count == 0) return new Dictionary<Guid, AttendanceEntryTotals>();
        var device = deviceId ?? Guid.Empty;

        var counts = await Entries.AsNoTracking()
            .Where(e => attendanceIds.Contains(e.AttendanceId) && e.UndoneAt == null)
            .GroupBy(e => new { e.AttendanceId, e.TicketId })
            .Select(g => new { g.Key.AttendanceId, g.Key.TicketId, Total = g.Count(), Mine = g.Count(e => e.DeviceId == device) })
            .ToListAsync(cancellationToken);
        var stamps = await Entries.AsNoTracking()
            .Where(e => attendanceIds.Contains(e.AttendanceId))
            .GroupBy(e => e.AttendanceId)
            .Select(g => new
            {
                AttendanceId = g.Key,
                Recorded = g.Count(),
                Undone = g.Count(e => e.UndoneAt != null),
                LastRecordedAt = g.Max(e => (DateTimeOffset?)e.RecordedAt),
                LastUndoneAt = g.Max(e => e.UndoneAt),
            })
            .ToListAsync(cancellationToken);

        return stamps.ToDictionary(
            s => s.AttendanceId,
            s =>
            {
                var lines = counts.Where(c => c.AttendanceId == s.AttendanceId).ToList();
                return new AttendanceEntryTotals(
                    lines.Where(c => c.TicketId is not null).ToDictionary(c => c.TicketId!.Value, c => c.Total),
                    lines.Where(c => c.TicketId is null).Sum(c => c.Total),
                    lines.Where(c => c.TicketId is not null).ToDictionary(c => c.TicketId!.Value, c => c.Mine),
                    lines.Where(c => c.TicketId is null).Sum(c => c.Mine),
                    new AttendanceEntryStamp(s.Recorded, s.Undone, s.LastRecordedAt, s.LastUndoneAt));
            });
    }

    public async Task<AttendanceEntryStamp> EntryStampAsync(Guid attendanceId, CancellationToken cancellationToken = default)
    {
        var stamp = await Entries.AsNoTracking()
            .Where(e => e.AttendanceId == attendanceId)
            .GroupBy(e => e.AttendanceId)
            .Select(g => new
            {
                Recorded = g.Count(),
                Undone = g.Count(e => e.UndoneAt != null),
                LastRecordedAt = g.Max(e => (DateTimeOffset?)e.RecordedAt),
                LastUndoneAt = g.Max(e => e.UndoneAt),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return stamp is null ? AttendanceEntryStamp.None : new(stamp.Recorded, stamp.Undone, stamp.LastRecordedAt, stamp.LastUndoneAt);
    }

    public Task<int> OtherDevicesSinceAsync(Guid attendanceId, Guid? deviceId, DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        var device = deviceId ?? Guid.Empty;
        return Entries.AsNoTracking()
            .Where(e => e.AttendanceId == attendanceId && e.RecordedAt >= since && e.DeviceId != device)
            .Select(e => e.DeviceId)
            .Distinct()
            .CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MatchAttendanceEntry>> GetEntriesAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default) =>
        entryIds.Count == 0 ? [] : await Entries.Where(e => entryIds.Contains(e.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchAttendanceEntry>> GetAllEntriesAsync(Guid attendanceId, CancellationToken cancellationToken = default) =>
        await Entries.Where(e => e.AttendanceId == attendanceId).ToListAsync(cancellationToken);

    public void Add(MatchAttendance attendance) => Attendances.Add(attendance);

    public void Remove(MatchAttendance attendance) => Attendances.Remove(attendance);

    public void AddEntry(MatchAttendanceEntry entry) => Entries.Add(entry);

    public void RemoveEntries(IEnumerable<MatchAttendanceEntry> entries) => Entries.RemoveRange(entries);
}

internal sealed class OwnMatchStore(AppDbContext db) : IOwnMatchStore
{
    private DbSet<OwnMatch> Matches => db.Set<OwnMatch>();

    public Task<OwnMatch?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Matches.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);

    public async Task<IReadOnlyList<OwnMatch>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        await Matches.Where(m => m.ClubId == clubId).OrderBy(m => m.KickoffAt).ToListAsync(cancellationToken);

    public void Add(OwnMatch match) => Matches.Add(match);

    public void Remove(OwnMatch match) => Matches.Remove(match);
}
