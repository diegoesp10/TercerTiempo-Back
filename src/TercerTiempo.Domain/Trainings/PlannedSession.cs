using TercerTiempo.Domain.Common;

namespace TercerTiempo.Domain.Trainings;

// La planificación propia de un entrenador: sesiones con sus ejercicios en su calendario, sin plantilla, sin jugadores y
// sin asistencia. Es su cuaderno, así que se puede cambiar también después de la fecha. Los ejercicios son copias, como
// en los entrenamientos de una plantilla: pueden salir de su biblioteca propia o escribirse sueltos.
public sealed class PlannedSession : AggregateRoot
{
    private readonly List<PlannedSessionItem> _items = [];

    public Guid CoachId { get; private set; }
    public TrainingKind Kind { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public DateTimeOffset StartsAt { get; private set; }
    public int DurationMinutes { get; private set; }
    public string? Location { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<PlannedSessionItem> Items => _items.AsReadOnly();

    private PlannedSession() { }

    public static PlannedSession Plan(
        Guid coachId, TrainingKind kind, string? title, DateTimeOffset startsAt, int durationMinutes, string? location, string? notes,
        IReadOnlyList<TrainingItemDraft> items, DateTimeOffset now)
    {
        var session = new PlannedSession
        {
            Id = NewId(),
            CoachId = Guard.NotEmpty(coachId, nameof(coachId)),
            CreatedAt = now,
        };
        session.Apply(kind, title, startsAt, durationMinutes, location, notes, now);
        session.ReplaceItems(items, now);
        return session;
    }

    public bool IsOwnedBy(Guid coachId) => CoachId == coachId;

    // Con ejercicios, la sesión dura lo que suman.
    public void Update(TrainingKind kind, string? title, DateTimeOffset startsAt, int durationMinutes, string? location, string? notes, DateTimeOffset now) =>
        Apply(kind, title, startsAt, _items.Count > 0 ? _items.Sum(i => i.DurationMinutes) : durationMinutes, location, notes, now);

    public void ReplaceItems(IReadOnlyList<TrainingItemDraft> drafts, DateTimeOffset now)
    {
        var items = TrainingItemRules.Checked(drafts, out var planned);
        _items.Clear();
        _items.AddRange(items.Select((draft, order) => PlannedSessionItem.Create(Id, order, draft)));
        if (planned is { } minutes) DurationMinutes = minutes;
        UpdatedAt = now;
    }

    private void Apply(TrainingKind kind, string? title, DateTimeOffset startsAt, int durationMinutes, string? location, string? notes, DateTimeOffset now)
    {
        var details = SessionDetails.Checked(kind, title, startsAt, durationMinutes, location, notes);
        Kind = details.Kind;
        Title = details.Title;
        StartsAt = details.StartsAt;
        DurationMinutes = details.DurationMinutes;
        Location = details.Location;
        Notes = details.Notes;
        UpdatedAt = now;
    }
}

public sealed class PlannedSessionItem : Entity
{
    public Guid SessionId { get; private set; }
    public int Order { get; private set; }
    public Guid? ExerciseId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public ExerciseType Type { get; private set; }
    public int DurationMinutes { get; private set; }
    public string? Notes { get; private set; }
    public TrainingGroup Groups { get; private set; }

    private PlannedSessionItem() { }

    // El borrador ya viene comprobado (TrainingItemRules).
    internal static PlannedSessionItem Create(Guid sessionId, int order, TrainingItemDraft draft) => new()
    {
        Id = NewId(),
        SessionId = sessionId,
        Order = order,
        ExerciseId = draft.ExerciseId,
        Name = draft.Name,
        Type = draft.Type,
        DurationMinutes = draft.DurationMinutes,
        Notes = draft.Notes,
        Groups = draft.Groups,
    };
}

public interface IPlannedSessionStore
{
    Task<PlannedSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PlannedSession>> GetByCoachAsync(Guid coachId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default);
    void Add(PlannedSession session);
    void Remove(PlannedSession session);
}
