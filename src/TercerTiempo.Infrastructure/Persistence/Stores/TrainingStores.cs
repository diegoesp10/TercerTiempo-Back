using Microsoft.EntityFrameworkCore;
using TercerTiempo.Domain.Trainings;

namespace TercerTiempo.Infrastructure.Persistence.Stores;

internal sealed class ExerciseStore(AppDbContext db) : IExerciseStore
{
    public Task<Exercise?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Exercises.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Exercise>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var list = ids.Distinct().ToList();
        return list.Count == 0 ? [] : await db.Exercises.Where(e => list.Contains(e.Id)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Exercise>> GetBySquadAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        await db.Exercises.Where(e => e.SquadId == squadId).OrderBy(e => e.Type).ThenBy(e => e.Name).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Exercise>> GetByCoachAsync(Guid coachId, CancellationToken cancellationToken = default) =>
        await db.Exercises.Where(e => e.CoachId == coachId).OrderBy(e => e.Type).ThenBy(e => e.Name).ToListAsync(cancellationToken);

    public void Add(Exercise exercise) => db.Exercises.Add(exercise);

    public async Task RemoveAsync(Exercise exercise, CancellationToken cancellationToken = default)
    {
        await db.Set<TrainingItem>().Where(i => i.ExerciseId == exercise.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.ExerciseId, (Guid?)null), cancellationToken);
        await db.Set<PlannedSessionItem>().Where(i => i.ExerciseId == exercise.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.ExerciseId, (Guid?)null), cancellationToken);
        db.Exercises.Remove(exercise);
    }
}

internal sealed class PlannedSessionStore(AppDbContext db) : IPlannedSessionStore
{
    public Task<PlannedSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.PlannedSessions.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PlannedSession>> GetByCoachAsync(Guid coachId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) =>
        await db.PlannedSessions
            .Where(s => s.CoachId == coachId && s.StartsAt >= from && s.StartsAt < to)
            .OrderBy(s => s.StartsAt)
            .ToListAsync(cancellationToken);

    public void Add(PlannedSession session) => db.PlannedSessions.Add(session);

    public void Remove(PlannedSession session) => db.PlannedSessions.Remove(session);
}

internal sealed class TrainingStore(AppDbContext db) : ITrainingStore
{
    public Task<TrainingSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.TrainingSessions.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<TrainingSession>> GetBySquadAsync(Guid squadId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) =>
        await db.TrainingSessions
            .Where(s => s.SquadId == squadId && s.StartsAt >= from && s.StartsAt < to)
            .OrderBy(s => s.StartsAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<TrainingSession>> GetUpcomingAsync(Guid squadId, DateTimeOffset from, int take, CancellationToken cancellationToken = default) =>
        await db.TrainingSessions
            .Where(s => s.SquadId == squadId && s.StartsAt >= from)
            .OrderBy(s => s.StartsAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<TrainingSession>> GetBySquadPlayerAsync(Guid squadPlayerId, CancellationToken cancellationToken = default) =>
        await db.TrainingSessions
            .Where(s => s.Attendance.Any(a => a.SquadPlayerId == squadPlayerId))
            .OrderBy(s => s.StartsAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<TrainingSession>> GetByTrialPlayerAsync(Guid trialPlayerId, CancellationToken cancellationToken = default) =>
        await db.TrainingSessions
            .Where(s => s.Attendance.Any(a => a.TrialPlayerId == trialPlayerId))
            .OrderBy(s => s.StartsAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, TrialAttendanceCounts>> CountTrialAttendanceAsync(Guid squadId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var rows = await db.TrainingSessions
            .Where(s => s.SquadId == squadId)
            .SelectMany(s => s.Attendance.Select(a => new { a.TrialPlayerId, a.Status, Done = s.StartsAt.AddMinutes(s.DurationMinutes) <= now }))
            .Where(a => a.TrialPlayerId != null)
            .GroupBy(a => a.TrialPlayerId!.Value)
            .Select(g => new
            {
                TrialPlayerId = g.Key,
                Sessions = g.Count(),
                Attended = g.Count(a => a.Status == AttendanceStatus.Attended || (a.Done && a.Status == AttendanceStatus.Expected)),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.TrialPlayerId, r => new TrialAttendanceCounts(r.Sessions, r.Attended));
    }

    public async Task<TrainingHistory> GetHistoryAsync(
        IReadOnlyCollection<Guid> squadIds, DateTimeOffset from, DateTimeOffset to, IReadOnlyCollection<Guid>? squadPlayerIds, CancellationToken cancellationToken = default)
    {
        if (squadIds.Count == 0 || from >= to) return new TrainingHistory([], []);
        // IgnoreAutoIncludes: aquí solo hacen falta la hora, la duración, el tipo y el estado de cada línea, no las sesiones enteras.
        var sessions = db.TrainingSessions.AsNoTracking().IgnoreAutoIncludes()
            .Where(s => squadIds.Contains(s.SquadId) && s.StartsAt >= from && s.StartsAt < to);
        var slots = await sessions
            .Select(s => new TrainingSlot(s.Id, s.SquadId, s.StartsAt, s.DurationMinutes, s.Kind, s.Title))
            .ToListAsync(cancellationToken);
        if (slots.Count == 0) return new TrainingHistory([], []);

        var lines = sessions.SelectMany(s => s.Attendance).Where(a => a.SquadPlayerId != null);
        if (squadPlayerIds is not null) lines = lines.Where(a => squadPlayerIds.Contains(a.SquadPlayerId!.Value));
        var marks = await lines
            .Select(a => new AttendanceMark(a.SessionId, a.SquadPlayerId!.Value, a.Status, a.Reason))
            .ToListAsync(cancellationToken);
        return new TrainingHistory(slots, marks);
    }

    public void Add(TrainingSession session) => db.TrainingSessions.Add(session);

    public void Remove(TrainingSession session) => db.TrainingSessions.Remove(session);
}

internal sealed class TrialPlayerStore(AppDbContext db) : ITrialPlayerStore
{
    public Task<TrialPlayer?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.TrialPlayers.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<IReadOnlyList<TrialPlayer>> GetBySquadAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        await db.TrialPlayers.Where(t => t.SquadId == squadId).OrderBy(t => t.PromotedAt != null).ThenBy(t => t.FullName).ToListAsync(cancellationToken);

    public void Add(TrialPlayer trialPlayer) => db.TrialPlayers.Add(trialPlayer);

    public void Remove(TrialPlayer trialPlayer) => db.TrialPlayers.Remove(trialPlayer);
}

internal sealed class CallUpStore(AppDbContext db) : ICallUpStore
{
    public Task<MatchCallUp?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.MatchCallUps.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<MatchCallUp?> GetByMatchAsync(Guid squadId, Guid matchId, CancellationToken cancellationToken = default) =>
        db.MatchCallUps.FirstOrDefaultAsync(c => c.SquadId == squadId && c.MatchId == matchId, cancellationToken);

    public async Task<CallUpStampRow?> GetStampRowAsync(Guid squadId, Guid matchId, CancellationToken cancellationToken = default)
    {
        var head = await db.MatchCallUps.AsNoTracking()
            .Where(c => c.SquadId == squadId && c.MatchId == matchId && c.Status == CallUpStatus.Published)
            .Select(c => new { c.Id, c.UpdatedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (head is null) return null;

        var lines = await db.Set<CallUpEntry>().AsNoTracking()
            .Where(e => e.CallUpId == head.Id)
            .Select(e => new CallUpStampLine(e.SquadPlayerId, e.Called, e.Response, e.NotifiedAt, e.SeenAt))
            .ToListAsync(cancellationToken);
        return new CallUpStampRow(head.Id, head.UpdatedAt, lines);
    }

    public async Task<IReadOnlyList<MatchCallUp>> GetPublishedBySquadAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        await db.MatchCallUps.Where(c => c.SquadId == squadId && c.Status == CallUpStatus.Published).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchCallUp>> GetBySquadAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        await db.MatchCallUps.Where(c => c.SquadId == squadId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MatchCallUp>> GetBySquadAndMatchesAsync(
        Guid squadId, IEnumerable<Guid> matchIds, bool publishedOnly, CancellationToken cancellationToken = default)
    {
        var list = matchIds.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.MatchCallUps
            .Where(c => c.SquadId == squadId && list.Contains(c.MatchId) && (!publishedOnly || c.Status == CallUpStatus.Published))
            .ToListAsync(cancellationToken);
    }

    public Task<int?> GetLatestSizeAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        db.MatchCallUps.AsNoTracking().IgnoreAutoIncludes()
            .Where(c => c.SquadId == squadId && c.Size != null)
            .OrderByDescending(c => c.UpdatedAt)
            .Select(c => c.Size)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(MatchCallUp callUp) => db.MatchCallUps.Add(callUp);
}
