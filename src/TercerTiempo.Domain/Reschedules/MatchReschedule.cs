using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Squads;

namespace TercerTiempo.Domain.Reschedules;

public enum RescheduleStatus
{
    // Abierta: los dos equipos se mandan propuestas y mensajes hasta que uno acepta la última del otro.
    Negotiating = 1,

    // Los dos están de acuerdo con la fecha y hora nuevas; falta que la federación lo cambie en el calendario.
    Agreed = 2,

    // La federación ya ha puesto el partido a la fecha y hora acordadas (lo dice el calendario de la liga).
    Applied = 3,

    // El equipo al que se le pidió el cambio lo ha rechazado.
    Declined = 4,

    // El equipo que lo pidió lo ha retirado antes de llegar a un acuerdo.
    Withdrawn = 5,

    // Uno de los dos ha anulado el acuerdo antes de que la federación lo aplicara (no lo admite, se lo han pensado...).
    Cancelled = 6,

    // El partido empezó, se jugó o se canceló sin que el cambio llegara a aplicarse.
    Expired = 7,
}

public enum RescheduleEntryKind
{
    Proposal = 1,
    Message = 2,
    Accepted = 3,
    Declined = 4,
    Withdrawn = 5,
    Cancelled = 6,
    SentToFederation = 7,
    MarkedSent = 8,
    Applied = 9,
    Expired = 10,
}

// Quien escribe en nombre de su equipo, tal como es en ese momento: la cuenta del club con su nombre o el técnico con su
// nombre y su función en la plantilla.
public sealed record RescheduleActor(Guid TeamId, Guid? ClubId, Guid? CoachId, Guid? UserId, string Name, StaffRole? StaffRole = null);

// Cambio de horario de un partido que aún no se ha jugado: la cuenta del club o un técnico con licencia de uno de los dos
// equipos propone otra fecha y hora; el otro equipo la acepta, propone otra o la rechaza, y entre medias se escriben. Cuando
// uno acepta la última propuesta del otro hay acuerdo y se manda a la federación, que es quien cambia el calendario: la
// fecha del partido en la app no se toca a mano (manda la liga), y la solicitud pasa sola a aplicada cuando el calendario
// publica la hora acordada. Un partido tiene como mucho una solicitud abierta (en negociación o con acuerdo sin aplicar).
public sealed class MatchReschedule : AggregateRoot
{
    public const int MaxTextLength = 1000;
    public const int MaxAuthorNameLength = 150;
    public const int MaxEmailLength = 256;

    // Hasta cuántos días por delante se puede proponer una fecha.
    public const int MaxDaysAhead = 365;

    // El calendario de la liga guarda la hora al minuto: la acordada y la publicada son la misma si no se separan más.
    public static readonly TimeSpan SameKickoffTolerance = TimeSpan.FromMinutes(1);

    // Un acuerdo cuya hora pasó hace más de esto sin que el calendario la recogiera ya no se va a aplicar.
    public static readonly TimeSpan AgreedGrace = TimeSpan.FromHours(3);

    private readonly List<RescheduleEntry> _entries = [];

    public Guid MatchId { get; private set; }
    public Guid RequestedByTeamId { get; private set; }
    public Guid RespondingTeamId { get; private set; }
    public RescheduleStatus Status { get; private set; }

    // La fecha que tenía el partido al abrir la solicitud (la de uno aplazado, la que tenía antes de aplazarse).
    public DateTimeOffset OriginalKickoffAt { get; private set; }
    public DateTimeOffset? AgreedKickoffAt { get; private set; }
    public DateTimeOffset? AgreedAt { get; private set; }

    // Cuándo salió hacia la federación: por correo de la app (FederationSentTo, la dirección) o presentado a mano por uno de
    // los clubes (sin dirección).
    public DateTimeOffset? FederationSentAt { get; private set; }
    public string? FederationSentTo { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<RescheduleEntry> Entries => _entries.AsReadOnly();

    // En negociación o con acuerdo sin aplicar: es la que cuenta del partido y bloquea abrir otra.
    public bool IsOpen => Status is RescheduleStatus.Negotiating or RescheduleStatus.Agreed;

    // La propuesta que está sobre la mesa: la última, mientras se negocia.
    public RescheduleEntry? CurrentProposal =>
        Status == RescheduleStatus.Negotiating ? _entries.Where(e => e.Kind == RescheduleEntryKind.Proposal).MaxBy(e => e.Sequence) : null;

    // El equipo que tiene que contestar la propuesta que está sobre la mesa (el que no la hizo).
    public Guid? AwaitingTeamId => CurrentProposal is { } proposal ? OtherTeam(proposal.TeamId!.Value) : null;

    private MatchReschedule() { }

    // Se puede pedir con el partido programado y sin empezar, o aplazado (sin jugar), que es cuando más falta hace una fecha.
    public static bool CanBeRequested(Match match, DateTimeOffset now) =>
        (match.Status == MatchStatus.Scheduled && match.KickoffAt > now) || match.Status == MatchStatus.Postponed;

    public static MatchReschedule Open(Match match, RescheduleActor actor, DateTimeOffset kickoffAt, string? message, DateTimeOffset now)
    {
        if (!CanBeRequested(match, now)) throw new DomainException(ErrorCode.RescheduleMatchNotUpcoming);
        if (!match.Involves(actor.TeamId)) throw new DomainException(ErrorCode.MatchTeamNotInvolved);

        var reschedule = new MatchReschedule
        {
            Id = NewId(),
            MatchId = match.Id,
            RequestedByTeamId = actor.TeamId,
            RespondingTeamId = match.OpponentOf(actor.TeamId),
            Status = RescheduleStatus.Negotiating,
            OriginalKickoffAt = match.KickoffAt,
            CreatedAt = now,
            UpdatedAt = now,
        };
        reschedule.EnsureProposable(match, kickoffAt, now);
        reschedule.Add(RescheduleEntryKind.Proposal, actor, kickoffAt, message, now);
        return reschedule;
    }

    public bool Involves(Guid teamId) => RequestedByTeamId == teamId || RespondingTeamId == teamId;

    public Guid OtherTeam(Guid teamId) =>
        teamId == RequestedByTeamId ? RespondingTeamId
        : teamId == RespondingTeamId ? RequestedByTeamId
        : throw new DomainException(ErrorCode.MatchTeamNotInvolved);

    // Otra fecha y hora: una contrapropuesta del que tenía que contestar o un cambio de la propia. La última es la que vale.
    public RescheduleEntry Propose(Match match, RescheduleActor actor, DateTimeOffset kickoffAt, string? message, DateTimeOffset now)
    {
        EnsureActor(actor);
        EnsureNegotiating();
        if (!CanBeRequested(match, now)) throw new DomainException(ErrorCode.RescheduleMatchNotUpcoming);
        EnsureProposable(match, kickoffAt, now);
        return Add(RescheduleEntryKind.Proposal, actor, kickoffAt, message, now);
    }

    // Aceptar la propuesta que está sobre la mesa, que tiene que ser del otro equipo y seguir por delante.
    public RescheduleEntry Accept(RescheduleActor actor, Guid proposalId, DateTimeOffset now)
    {
        EnsureActor(actor);
        EnsureNegotiating();
        var proposal = CurrentProposal!;
        if (proposal.Id != proposalId) throw new DomainException(ErrorCode.RescheduleProposalChanged);
        if (proposal.TeamId == actor.TeamId) throw new DomainException(ErrorCode.RescheduleOwnProposal);
        if (proposal.KickoffAt is not { } kickoff || kickoff <= now) throw new DomainException(ErrorCode.RescheduleProposalPast);

        Status = RescheduleStatus.Agreed;
        AgreedKickoffAt = kickoff;
        AgreedAt = now;
        return Add(RescheduleEntryKind.Accepted, actor, kickoff, null, now);
    }

    // Cerrar sin acuerdo: si es el que lo pidió, lo retira; si es el otro, lo rechaza.
    public RescheduleEntry End(RescheduleActor actor, string? message, DateTimeOffset now)
    {
        EnsureActor(actor);
        EnsureNegotiating();
        var withdrawn = actor.TeamId == RequestedByTeamId;
        Close(withdrawn ? RescheduleStatus.Withdrawn : RescheduleStatus.Declined, now);
        return Add(withdrawn ? RescheduleEntryKind.Withdrawn : RescheduleEntryKind.Declined, actor, null, message, now);
    }

    // Anular un acuerdo que la federación todavía no ha aplicado (no lo admite, se lo han pensado...).
    public RescheduleEntry Cancel(RescheduleActor actor, string? message, DateTimeOffset now)
    {
        EnsureActor(actor);
        if (Status != RescheduleStatus.Agreed) throw new DomainException(ErrorCode.RescheduleNotAgreed);
        Close(RescheduleStatus.Cancelled, now);
        return Add(RescheduleEntryKind.Cancelled, actor, AgreedKickoffAt, message, now);
    }

    public RescheduleEntry Say(RescheduleActor actor, string text, DateTimeOffset now)
    {
        EnsureActor(actor);
        if (!IsOpen) throw new DomainException(ErrorCode.RescheduleClosed);
        return Add(RescheduleEntryKind.Message, actor, null, Guard.NotEmpty(text, "mensaje", MaxTextLength), now);
    }

    // El acuerdo ha salido por correo hacia la federación (lo manda la app al aceptarlo, o después, al pulsar «Enviar»).
    public RescheduleEntry MarkSentToFederation(RescheduleActor actor, string email, DateTimeOffset now)
    {
        EnsureActor(actor);
        EnsureAgreedUnsent();
        FederationSentAt = now;
        FederationSentTo = Guard.NotEmpty(email, "correo de la federación", MaxEmailLength);
        return Add(RescheduleEntryKind.SentToFederation, actor, AgreedKickoffAt, FederationSentTo, now);
    }

    // Uno de los clubes lo ha presentado él en la federación (sin correo configurado, o por su cuenta).
    public RescheduleEntry MarkPresented(RescheduleActor actor, DateTimeOffset now)
    {
        EnsureActor(actor);
        EnsureAgreedUnsent();
        FederationSentAt = now;
        FederationSentTo = null;
        return Add(RescheduleEntryKind.MarkedSent, actor, AgreedKickoffAt, null, now);
    }

    // Lo que dice el calendario de la liga ahora mismo, sin cambiar nada: para enseñarla al día aunque el trabajo que la
    // pone al día no haya pasado todavía.
    public RescheduleStatus StatusFor(Match match, DateTimeOffset now) => Evaluate(match, now) ?? Status;

    // La pone al día con el calendario: aplicada si la liga ya tiene la hora acordada; caducada si el partido empezó, se
    // jugó o se canceló, o si la hora acordada pasó sin aplicarse. Devuelve la anotación nueva (null si no cambia nada).
    public RescheduleEntry? Refresh(Match match, DateTimeOffset now)
    {
        if (match.Id != MatchId) throw new DomainException(ErrorCode.MatchTeamNotInvolved);
        if (Evaluate(match, now) is not { } next) return null;

        Close(next, now);
        return next == RescheduleStatus.Applied
            ? Add(RescheduleEntryKind.Applied, null, match.KickoffAt, null, now)
            : Add(RescheduleEntryKind.Expired, null, null, null, now);
    }

    private RescheduleStatus? Evaluate(Match match, DateTimeOffset now)
    {
        if (!IsOpen) return null;

        // Uno aplazado conserva la fecha de antes: hasta que la liga no lo vuelve a programar no cuenta como aplicada.
        if (Status == RescheduleStatus.Agreed && AgreedKickoffAt is { } agreed
            && match.Status is not (MatchStatus.Cancelled or MatchStatus.Postponed)
            && (match.KickoffAt - agreed).Duration() <= SameKickoffTolerance)
            return RescheduleStatus.Applied;

        if (match.Status is MatchStatus.InProgress or MatchStatus.Played or MatchStatus.Cancelled) return RescheduleStatus.Expired;
        if (match.Status == MatchStatus.Scheduled && match.KickoffAt <= now) return RescheduleStatus.Expired;
        if (Status == RescheduleStatus.Agreed && AgreedKickoffAt is { } late && late + AgreedGrace <= now) return RescheduleStatus.Expired;
        return null;
    }

    private void EnsureProposable(Match match, DateTimeOffset kickoffAt, DateTimeOffset now)
    {
        if (kickoffAt <= now) throw new DomainException(ErrorCode.RescheduleTimeInPast);
        if (kickoffAt > now.AddDays(MaxDaysAhead)) throw new DomainException(ErrorCode.RescheduleTimeTooFar, MaxDaysAhead);
        if (match.Status == MatchStatus.Scheduled && (match.KickoffAt - kickoffAt).Duration() <= SameKickoffTolerance)
            throw new DomainException(ErrorCode.RescheduleSameTime);
    }

    private void EnsureActor(RescheduleActor actor)
    {
        if (!Involves(actor.TeamId)) throw new DomainException(ErrorCode.MatchTeamNotInvolved);
        if (actor.ClubId is null == actor.CoachId is null) throw new DomainException(ErrorCode.RescheduleNotAllowed);
    }

    private void EnsureNegotiating()
    {
        if (Status == RescheduleStatus.Agreed) throw new DomainException(ErrorCode.RescheduleAlreadyAgreed);
        if (Status != RescheduleStatus.Negotiating) throw new DomainException(ErrorCode.RescheduleClosed);
    }

    private void EnsureAgreedUnsent()
    {
        if (Status != RescheduleStatus.Agreed) throw new DomainException(ErrorCode.RescheduleNotAgreed);
        if (FederationSentAt is not null) throw new DomainException(ErrorCode.RescheduleAlreadySent);
    }

    private void Close(RescheduleStatus status, DateTimeOffset now)
    {
        Status = status;
        ClosedAt = now;
    }

    private RescheduleEntry Add(RescheduleEntryKind kind, RescheduleActor? actor, DateTimeOffset? kickoffAt, string? text, DateTimeOffset now)
    {
        var entry = RescheduleEntry.Create(Id, _entries.Count + 1, kind, actor, kickoffAt, text, now);
        _entries.Add(entry);
        UpdatedAt = now;
        return entry;
    }
}

// Una línea de la conversación: una propuesta (con su fecha y hora), un mensaje, una decisión o lo que pasa solo (el envío
// a la federación, que el calendario la recoja, que caduque). Las que pasan solas no tienen equipo ni autor.
public sealed class RescheduleEntry : Entity
{
    public Guid RescheduleId { get; private set; }
    public int Sequence { get; private set; }
    public RescheduleEntryKind Kind { get; private set; }
    public Guid? TeamId { get; private set; }
    public Guid? ClubId { get; private set; }
    public Guid? CoachId { get; private set; }
    public Guid? UserId { get; private set; }
    public string? AuthorName { get; private set; }
    public StaffRole? AuthorStaffRole { get; private set; }
    public DateTimeOffset? KickoffAt { get; private set; }
    public string? Text { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private RescheduleEntry() { }

    internal static RescheduleEntry Create(
        Guid rescheduleId, int sequence, RescheduleEntryKind kind, RescheduleActor? actor, DateTimeOffset? kickoffAt, string? text, DateTimeOffset now) =>
        new()
        {
            Id = NewId(),
            RescheduleId = rescheduleId,
            Sequence = sequence,
            Kind = kind,
            TeamId = actor?.TeamId,
            ClubId = actor?.ClubId,
            CoachId = actor?.CoachId,
            UserId = actor?.UserId,
            AuthorName = actor is null ? null : Guard.NotEmpty(actor.Name, "autor", MatchReschedule.MaxAuthorNameLength),
            AuthorStaffRole = actor?.CoachId is null ? null : actor.StaffRole,
            KickoffAt = kickoffAt,
            Text = string.IsNullOrWhiteSpace(text) ? null : Guard.NotEmpty(text, "texto", MatchReschedule.MaxTextLength),
            CreatedAt = now,
        };
}

public interface IMatchRescheduleStore
{
    Task<MatchReschedule?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    // Todas las del partido, de la más reciente a la más antigua.
    Task<IReadOnlyList<MatchReschedule>> GetByMatchAsync(Guid matchId, CancellationToken cancellationToken = default);

    // Las de esos equipos que siguen abiertas o se cerraron después de closedAfter, de la más reciente a la más antigua.
    Task<IReadOnlyList<MatchReschedule>> GetForTeamsAsync(IReadOnlyCollection<Guid> teamIds, DateTimeOffset closedAfter, CancellationToken cancellationToken = default);

    // Las abiertas de cualquier partido (con seguimiento), para ponerlas al día con el calendario.
    Task<IReadOnlyList<MatchReschedule>> GetOpenAsync(CancellationToken cancellationToken = default);

    // Huella barata de lo de un partido: cuántas hay y cuándo cambió la última (para preguntar a menudo).
    Task<(int Count, int Entries, DateTimeOffset? LastUpdatedAt)> GetStampAsync(Guid matchId, CancellationToken cancellationToken = default);

    void Add(MatchReschedule reschedule);
}
