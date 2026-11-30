using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Domain.Follows;

public enum FollowKind
{
    Team = 1,
    Player = 2,
}

// Quién sigue: una cuenta de jugador o una de entrenador, nunca un club.
public readonly record struct FollowOwner(Guid? PlayerId, Guid? CoachId)
{
    public static FollowOwner ForPlayer(Guid playerId) => new(Guard.NotEmpty(playerId, nameof(playerId)), null);

    public static FollowOwner ForCoach(Guid coachId) => new(null, Guard.NotEmpty(coachId, nameof(coachId)));
}

// El ojeo de un jugador o un entrenador: sigue un equipo o la ficha de un jugador en la plantilla publicada de su
// equipo y apunta lo que quiera en una nota que solo ve él. Solo enseña lo público de la liga (próximos partidos y
// números de las actas oficiales); no abre nada privado de ningún club.
public sealed class Follow : AggregateRoot
{
    public const int MaxNoteLength = 2000;
    public const int MaxPerAccount = 100;

    public Guid? PlayerId { get; private set; }
    public Guid? CoachId { get; private set; }
    public FollowKind Kind { get; private set; }
    public Guid TeamId { get; private set; }
    public Guid? RosterEntryId { get; private set; }
    public string? Note { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public FollowOwner Owner => new(PlayerId, CoachId);

    private Follow() { }

    public static Follow Team(FollowOwner owner, Guid teamId, string? note, DateTimeOffset now) =>
        Create(owner, FollowKind.Team, Guard.NotEmpty(teamId, nameof(teamId)), null, note, now);

    // El jugador se sigue por su ficha: va con su equipo, que es de donde salen sus partidos y sus actas.
    public static Follow Player(FollowOwner owner, RosterEntry entry, string? note, DateTimeOffset now) =>
        Create(owner, FollowKind.Player, entry.TeamId, entry.Id, note, now);

    private static Follow Create(FollowOwner owner, FollowKind kind, Guid teamId, Guid? rosterEntryId, string? note, DateTimeOffset now)
    {
        if ((owner.PlayerId is null) == (owner.CoachId is null))
            throw new ArgumentException("Sigue una cuenta de jugador o una de entrenador.", nameof(owner));

        var follow = new Follow
        {
            Id = NewId(),
            PlayerId = owner.PlayerId,
            CoachId = owner.CoachId,
            Kind = kind,
            TeamId = teamId,
            RosterEntryId = rosterEntryId,
            CreatedAt = now,
        };
        follow.SetNote(note, now);
        return follow;
    }

    public bool IsOwnedBy(FollowOwner owner) => owner.PlayerId is { } playerId
        ? PlayerId == playerId
        : owner.CoachId is { } coachId && CoachId == coachId;

    public bool Targets(FollowKind kind, Guid teamId, Guid? rosterEntryId) =>
        Kind == kind && (kind == FollowKind.Team ? TeamId == teamId : RosterEntryId == rosterEntryId);

    public void SetNote(string? note, DateTimeOffset now)
    {
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (text is { Length: > MaxNoteLength })
            throw new DomainException(ErrorCode.FollowNoteTooLong, MaxNoteLength);
        Note = text;
        UpdatedAt = now;
    }
}

public interface IFollowStore
{
    Task<Follow?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Follow>> GetByOwnerAsync(FollowOwner owner, CancellationToken cancellationToken = default);
    void Add(Follow follow);
    void Remove(Follow follow);
}
