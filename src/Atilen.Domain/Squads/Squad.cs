using Atilen.Domain.Common;
using Atilen.Domain.Players;
using Atilen.Domain.Common.Errors;

namespace Atilen.Domain.Squads;

public sealed class Squad : AggregateRoot
{
    private readonly List<SquadStaff> _staff = [];
    private readonly List<SquadPlayer> _players = [];

    public Guid TeamId { get; private set; }
    public Guid SeasonId { get; private set; }
    public SquadVisibility Visibility { get; private set; }
    // A cuántos se convoca en cada partido: siempre los mismos o, sin número, se pregunta en cada convocatoria.
    public int? CallUpSize { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    // Menos de 7 no se puede empezar un partido; más de 30 no cabe en ninguna acta.
    public const int MinCallUpSize = 7;
    public const int MaxCallUpSize = 30;

    public IReadOnlyCollection<SquadStaff> Staff => _staff.AsReadOnly();
    public IReadOnlyCollection<SquadPlayer> Players => _players.AsReadOnly();

    public IEnumerable<SquadPlayer> ActivePlayers => _players.Where(p => p.IsActive);

    private Squad() { }

    public static Squad Create(Guid teamId, Guid seasonId, Guid headCoachId, DateTimeOffset now, StaffRole role = StaffRole.HeadCoach, DateOnly? validUntil = null, Guid? appointmentId = null)
    {
        var squad = Open(teamId, seasonId, now);
        squad.AddStaff(headCoachId, role, now, validUntil, appointmentId);
        return squad;
    }

    // Plantilla sin cuerpo técnico: la abre el club, que trabaja en ella como su staff hasta que nombre técnicos.
    public static Squad Open(Guid teamId, Guid seasonId, DateTimeOffset now) => new()
    {
        Id = NewId(),
        TeamId = Guard.NotEmpty(teamId, nameof(teamId)),
        SeasonId = Guard.NotEmpty(seasonId, nameof(seasonId)),
        Visibility = SquadVisibility.Private,
        CreatedAt = now,
    };

    // ---------------------------------------------------------------- Cuerpo técnico

    public IEnumerable<SquadStaff> StaffOn(DateOnly today) => _staff.Where(s => s.IsActiveOn(today));

    public SquadStaff AddStaff(Guid coachId, StaffRole role, DateTimeOffset now, DateOnly? validUntil = null, Guid? appointmentId = null)
    {
        var today = Today(now);

        if (_staff.FirstOrDefault(s => s.CoachId == coachId && s.IsActive) is { } current)
        {
            if (current.IsActiveOn(today))
                throw new DomainException(ErrorCode.SquadAlreadyStaff);

            current.Renew(role, validUntil, appointmentId);
            return current;
        }

        var member = SquadStaff.Create(Id, coachId, role, now, validUntil, appointmentId);
        _staff.Add(member);
        return member;
    }

    public void RemoveStaff(Guid coachId, DateTimeOffset now)
    {
        var member = _staff.FirstOrDefault(s => s.CoachId == coachId && s.IsActive)
            ?? throw new DomainException(ErrorCode.SquadStaffNotMember);

        member.Leave(now);
    }

    public void SetStaffValidity(Guid coachId, DateOnly? validUntil)
    {
        var member = _staff.FirstOrDefault(s => s.CoachId == coachId && s.IsActive)
            ?? throw new DomainException(ErrorCode.SquadStaffNotMember);

        member.SetValidity(validUntil);
    }

    public SquadStaff? StaffMemberOf(Guid coachId, DateOnly today) =>
        _staff.FirstOrDefault(s => s.CoachId == coachId && s.IsActiveOn(today));

    public bool IsStaff(Guid coachId, DateOnly today) => StaffMemberOf(coachId, today) is not null;

    public bool IsHeadCoach(Guid coachId, DateOnly today) => StaffMemberOf(coachId, today)?.Role == StaffRole.HeadCoach;

    // Quien abre la plantilla hacia fuera (su visibilidad y los pases de cada partido): el primer entrenador vigente. El club
    // del equipo también, aparte (Club.Manages). El resto del cuerpo técnico la lleva, pero no decide quién más la ve.
    public bool CanGrantAccess(Guid coachId, DateOnly today) => IsHeadCoach(coachId, today);

    // ---------------------------------------------------------------- Jugadores

    public SquadPlayer AddPlayer(string fullName, Position? position, int? shirtNumber, Guid? rosterEntryId, DateTimeOffset now)
    {
        var normalized = NameNormalizer.Normalize(fullName);

        if (rosterEntryId is { } rosterId && _players.FirstOrDefault(p => p.RosterEntryId == rosterId) is { } fromRoster)
        {
            // Ya se importó esta ficha. Si causó baja no vuelve sola: se reincorpora a mano desde «De baja».
            if (!fromRoster.IsActive)
                throw new DomainException(ErrorCode.SquadPlayerLeftExists, fromRoster.FullName);
            fromRoster.Update(fullName, position ?? fromRoster.Position, shirtNumber ?? fromRoster.ShirtNumber);
            return fromRoster;
        }

        if (ActivePlayers.Any(p => p.NormalizedName == normalized))
            throw new DomainException(ErrorCode.SquadPlayerDuplicate, fullName.Trim());

        // Quien causó baja sigue en la plantilla con su historial: se le reincorpora, no se le crea otra ficha.
        if (_players.FirstOrDefault(p => !p.IsActive && PersonName.SamePerson(p.NormalizedName, normalized)) is { } former)
            throw new DomainException(ErrorCode.SquadPlayerLeftExists, former.FullName);

        var player = SquadPlayer.Create(Id, fullName, position, shirtNumber, rosterEntryId, now);
        _players.Add(player);
        return player;
    }

    public SquadPlayer GetPlayer(Guid squadPlayerId) =>
        _players.FirstOrDefault(p => p.Id == squadPlayerId)
            ?? throw new DomainException(ErrorCode.SquadPlayerNotMember);

    // Quien edita la ficha elige siempre la posición; solo la importación de la federación puede dejarla sin ella.
    public void UpdatePlayer(Guid squadPlayerId, string fullName, Position position, int? shirtNumber)
    {
        var player = GetPlayer(squadPlayerId);
        if (!player.IsActive)
            throw new DomainException(ErrorCode.SquadPlayerLeftReadOnly, player.FullName);
        var normalized = NameNormalizer.Normalize(fullName);

        if (ActivePlayers.Any(p => p.Id != squadPlayerId && p.NormalizedName == normalized))
            throw new DomainException(ErrorCode.SquadPlayerDuplicate, fullName.Trim());

        player.Update(fullName, position, shirtNumber);
    }

    public bool CompletePlayerPosition(Guid squadPlayerId, Position position) => GetPlayer(squadPlayerId).CompletePosition(position);

    // Dos fichas de la misma persona: la repetida se quita y la que se queda toma su posición y su dorsal si no tenía. Lo
    // que colgaba de la repetida (actas, convocatorias, asistencia…) lo pasa a la otra quien llama. Devuelve la cuenta que
    // tenía la repetida, para vincularla a la que se queda si esta no tenía ninguna.
    public Guid? MergePlayer(Guid keepId, Guid duplicateId)
    {
        if (keepId == duplicateId)
            throw new ArgumentException("Hay que juntar dos fichas distintas.", nameof(duplicateId));

        var keep = GetPlayer(keepId);
        var duplicate = GetPlayer(duplicateId);
        if (!keep.IsActive || !duplicate.IsActive)
            throw new DomainException(ErrorCode.SquadEntryInactive);

        keep.Update(keep.FullName, keep.Position ?? duplicate.Position, keep.ShirtNumber ?? duplicate.ShirtNumber);
        _players.Remove(duplicate);
        return duplicate.PlayerId;
    }

    public void RemovePlayer(Guid squadPlayerId, DateTimeOffset now)
    {
        var player = GetPlayer(squadPlayerId);
        if (!player.IsActive)
            throw new DomainException(ErrorCode.SquadPlayerAlreadyLeft);

        player.Leave(now);
    }

    // Vuelve con su historial (actas, asistencia, lesiones). No si mientras tanto se ha dado de alta otra ficha suya.
    public SquadPlayer ReinstatePlayer(Guid squadPlayerId)
    {
        var player = GetPlayer(squadPlayerId);
        if (player.IsActive)
            throw new DomainException(ErrorCode.SquadPlayerNotLeft, player.FullName);

        if (ActivePlayers.FirstOrDefault(p => PersonName.SamePerson(p.NormalizedName, player.NormalizedName)) is { } twin)
            throw new DomainException(ErrorCode.SquadPlayerDuplicate, twin.FullName);

        player.Reactivate();
        return player;
    }

    public SquadPlayer LinkPlayer(Guid squadPlayerId, Guid playerId)
    {
        var entry = GetPlayer(squadPlayerId);

        if (!entry.IsActive)
            throw new DomainException(ErrorCode.SquadEntryInactive);

        if (entry.PlayerId is { } current && current != playerId)
            throw new DomainException(ErrorCode.SquadEntryLinked);

        if (_players.Any(p => p.Id != squadPlayerId && p.IsActive && p.PlayerId == playerId))
            throw new DomainException(ErrorCode.SquadAlreadyLinkedHere);

        entry.Link(playerId);
        return entry;
    }

    public void UnlinkPlayer(Guid playerId)
    {
        var entry = PlayerEntryOf(playerId)
            ?? throw new DomainException(ErrorCode.SquadNotLinked);

        entry.Unlink();
    }

    public SquadPlayer? PlayerEntryOf(Guid playerId) => ActivePlayers.FirstOrDefault(p => p.PlayerId == playerId);

    public bool IsMember(Guid playerId) => PlayerEntryOf(playerId) is not null;

    // ---------------------------------------------------------------- Visibilidad e invitaciones

    public void SetVisibility(SquadVisibility visibility)
    {
        if (!Enum.IsDefined(visibility))
            throw new DomainException(ErrorCode.SquadInvalidVisibility);

        Visibility = visibility;
    }

    public void SetCallUpSize(int? size)
    {
        if (size is { } n && !IsValidCallUpSize(n))
            throw new DomainException(ErrorCode.CallUpSizeInvalid, MinCallUpSize, MaxCallUpSize);

        CallUpSize = size;
    }

    public static bool IsValidCallUpSize(int size) => size is >= MinCallUpSize and <= MaxCallUpSize;

    public void GeneratePlayerInviteCode(Guid squadPlayerId) => GetPlayer(squadPlayerId).GenerateInviteCode();

    public SquadPlayer InvitedPlayer(string code)
    {
        var normalized = InviteCodes.Normalize(code);
        return ActivePlayers.FirstOrDefault(p => !p.IsLinked && p.InviteCode != null && p.InviteCode == normalized)
            ?? throw new DomainException(ErrorCode.InviteCodeNotFound, code);
    }

    // Lo interno solo lo ven su cuerpo técnico y sus jugadores (el club y el administrador, aparte). Que la plantilla sea
    // pública no lo enseña a nadie: deja que otros pidan el acceso a lo de cada partido con un pase.
    public bool CanBeViewedBy(Guid? coachId, Guid? playerId, DateOnly today) =>
        (coachId is { } c && IsStaff(c, today))
        || (playerId is { } p && IsMember(p));

    public static DateOnly Today(DateTimeOffset now) => SpainTime.Today(now);
}
