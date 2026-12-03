using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Domain.Attendance;

public enum OwnMatchKind
{
    Friendly,
    Cup,
    Tournament,
    Other,
}

// Un partido en casa que no viene de la liga (un amistoso, uno de copa, un torneo o cualquier otra cosa por la que se cobre
// entrada): lo crea la cuenta del club desde la taquilla para poder llevarla. Es solo de la taquilla: no entra en la
// clasificación, las estadísticas, las sanciones ni las convocatorias, y la copia de los datos reales no lo toca. El rival
// es un nombre escrito a mano (puede no estar en ninguna liga); un torneo o una fiesta pueden ir sin rival, con su nombre.
public sealed class OwnMatch : AggregateRoot
{
    public const int MaxOpponentLength = 80;
    public const int MaxTitleLength = 80;
    public const int MaxVenueLength = 200;

    // Hasta dónde se puede poner la fecha: lo que se apunta tarde y lo que se prepara con tiempo.
    public static readonly TimeSpan MaxDistance = TimeSpan.FromDays(400);

    public Guid ClubId { get; private set; }
    public Guid TeamId { get; private set; }
    public OwnMatchKind Kind { get; private set; }
    public string? Opponent { get; private set; }
    public string? Title { get; private set; }
    public DateTimeOffset KickoffAt { get; private set; }
    public string? Venue { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private OwnMatch() { }

    public static OwnMatch Create(Guid clubId, Guid teamId, OwnMatchDraft draft, DateTimeOffset now)
    {
        var match = new OwnMatch
        {
            Id = NewId(),
            ClubId = Guard.NotEmpty(clubId, nameof(clubId)),
            CreatedAt = now,
        };
        match.Change(teamId, draft, now);
        return match;
    }

    public void Change(Guid teamId, OwnMatchDraft draft, DateTimeOffset now)
    {
        if (!Enum.IsDefined(draft.Kind))
            throw new DomainException(ErrorCode.CommonOutOfRange, "tipo de partido", 0, Enum.GetValues<OwnMatchKind>().Length - 1);
        var opponent = Optional(draft.Opponent, "rival", MaxOpponentLength);
        var title = Optional(draft.Title, "nombre", MaxTitleLength);
        if (opponent is null && title is null)
            throw new DomainException(ErrorCode.OwnMatchNameRequired);
        if (draft.KickoffAt < now - MaxDistance || draft.KickoffAt > now + MaxDistance)
            throw new DomainException(ErrorCode.OwnMatchDateOutOfRange);

        TeamId = Guard.NotEmpty(teamId, nameof(teamId));
        Kind = draft.Kind;
        Opponent = opponent;
        Title = title;
        KickoffAt = draft.KickoffAt;
        Venue = Optional(draft.Venue, "campo", MaxVenueLength);
        UpdatedAt = now;
    }

    // Cómo se nombra en las listas: contra quién se juega o, sin rival, el nombre que se le puso.
    public string Name => Opponent ?? Title ?? string.Empty;

    private static string? Optional(string? value, string name, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Guard.NotEmpty(value, name, maxLength);
}

public sealed record OwnMatchDraft(OwnMatchKind Kind, string? Opponent, string? Title, DateTimeOffset KickoffAt, string? Venue);

public interface IOwnMatchStore
{
    Task<OwnMatch?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OwnMatch>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default);
    void Add(OwnMatch match);
    void Remove(OwnMatch match);
}
