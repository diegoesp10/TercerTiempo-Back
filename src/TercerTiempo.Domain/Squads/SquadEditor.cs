using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;

namespace TercerTiempo.Domain.Squads;

// Quien escribe en los datos internos de una plantilla: solo un técnico vigente. Hasta el 30-11-2026 también el club del
// equipo; desde entonces el club consulta la plantilla y no la lleva (lo que apuntó antes conserva su RecordedByClubId).
public sealed class SquadEditor
{
    public Guid? CoachId { get; }
    public Guid? ClubId { get; }

    private SquadEditor(Guid? coachId, Guid? clubId)
    {
        CoachId = coachId;
        ClubId = clubId;
    }

    public static SquadEditor Coach(Guid coachId) => new(Guard.NotEmpty(coachId, nameof(coachId)), null);

    public static SquadEditor Club(Club club) => new(null, club.Id);

    public bool CanEdit(Squad squad, DateOnly today) =>
        CoachId is { } coachId && squad.IsStaff(coachId, today);
}
