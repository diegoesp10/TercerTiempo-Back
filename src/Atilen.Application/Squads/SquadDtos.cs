using Atilen.Application.Matches;
using Atilen.Application.Performances;
using Atilen.Application.Squads.Injuries;
using Atilen.Application.Stats;
using Atilen.Domain.Competitions;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;

namespace Atilen.Application.Squads;

public sealed record SquadSummaryDto(
    Guid Id,
    Guid TeamId,
    string TeamName,
    string TeamShortName,
    string? TeamCrestUrl,
    Guid CompetitionId,
    string CompetitionName,
    CompetitionLevel CompetitionLevel,
    Guid SeasonId,
    string SeasonLabel,
    SquadVisibility Visibility,
    int PlayersCount,
    int StaffCount,
    StaffRole? MyRole);

public sealed record SquadDetailDto(
    SquadSummaryDto Summary,
    bool CanInvitePlayers,
    bool CanManage,
    IReadOnlyList<SquadStaffDto> Staff,
    [property: System.ComponentModel.Description("Los que están en la plantilla: solo con ellos se convoca, se entrena y se hacen actas.")]
    IReadOnlyList<SquadPlayerDto> Players,
    [property: System.ComponentModel.Description("Los que estuvieron y causaron baja (leftOn), los últimos primero: se consultan, pero ya no entran en nada nuevo.")]
    IReadOnlyList<SquadPlayerDto> LeftPlayers,
    [property: System.ComponentModel.Description("A cuántos se convoca siempre; null: se pregunta en cada convocatoria.")]
    int? CallUpSize = null,
    [property: System.ComponentModel.Description("Quien mira ve todo lo del cuerpo técnico (agenda, convocatorias, lesiones, notas): el cuerpo técnico vigente o, solo para consultar, el club del equipo. Cambiar algo es CanManage, solo del cuerpo técnico.")]
    bool CanSupervise = false,
    [property: System.ComponentModel.Description("Puede abrir la plantilla hacia fuera: cambiar su visibilidad y dar o revocar pases. Solo el primer entrenador vigente o el club del equipo; el resto del cuerpo técnico la lleva (CanManage), pero no decide quién más la ve.")]
    bool CanGrantAccess = false);

public sealed record SquadStaffDto(Guid CoachId, string DisplayName, StaffRole Role, DateTimeOffset JoinedAt, DateOnly? ValidUntil, string? PhotoUrl = null);

public sealed record SquadPlayerDto(
    Guid Id,
    string FullName,
    Position? Position,
    int? ShirtNumber,
    bool FromRoster,
    bool Linked,
    string? LinkedPlayerName,
    SquadPlayerStatus Status,
    [property: System.ComponentModel.Description("Lesión abierta; solo la ven el cuerpo técnico y los jugadores vinculados.")]
    InjuryDto? Injury = null,
    string? InviteCode = null,
    [property: System.ComponentModel.Description("Foto de la ficha publicada por el club, si la ha subido.")]
    string? PhotoUrl = null,
    [property: System.ComponentModel.Description("Día en que causó baja (hora de España); null si sigue en la plantilla.")]
    DateOnly? LeftOn = null);

public sealed record SquadMatchDto(MatchDto Match, int EntriesRecorded);

public sealed record MatchSheetDto(
    SquadSummaryDto Squad,
    MatchDto Match,
    bool CanEdit,
    IReadOnlyList<MatchSheetEntryDto> Entries,
    [property: System.ComponentModel.Description("Datos del equipo en el partido (córners, posesión, tiros…); null si el cuerpo técnico no los ha apuntado.")]
    global::Atilen.Application.Squads.TeamStats.TeamMatchStatsDto? TeamStats = null,
    [property: System.ComponentModel.Description("El partido tiene convocatoria con algún convocado (solo para el club y el cuerpo técnico): el acta se prepara con esos jugadores.")]
    bool HasCallUp = false,
    [property: System.ComponentModel.Description("Ya está el acta oficial del partido: de ella salen los dorsales (sin ella no hay).")]
    bool OfficialSheet = false,
    [property: System.ComponentModel.Description("Es el próximo partido del equipo y su convocatoria todavía no se ha enviado (solo para el club y el cuerpo técnico, que la preparan).")]
    bool CallUpDue = false,
    [property: System.ComponentModel.Description("Solo para quien escribe el acta y con el acta oficial cerrada: los que jugaron en nuestro lado según la federación y no se han podido cruzar con ninguna ficha de la plantilla (para darles ficha y que tengan su línea).")]
    IReadOnlyList<OfficialUnmatchedPlayerDto>? OfficialUnmatched = null);

// Lo que dice el acta oficial cerrada de un jugador de la plantilla, en los términos del acta interna: con ello se
// precarga su línea (los goles incluyen los de penalti; con dos amarillas, la roja).
public sealed record MatchSheetOfficialLineDto(
    bool Started,
    [property: System.ComponentModel.Description("1-120: quien entra en el descuento cuenta 1.")]
    int MinutesPlayed,
    int Goals,
    int YellowCards,
    bool RedCard);

public sealed record OfficialUnmatchedPlayerDto(string FullName, int? ShirtNumber, bool Started, int MinutesPlayed, int Goals);

public sealed record MatchSheetEntryDto(
    SquadPlayerDto Player,
    PerformanceDto? Performance,
    [property: System.ComponentModel.Description("Va en la convocatoria del partido (solo para el club y el cuerpo técnico).")]
    bool CalledUp = false,
    [property: System.ComponentModel.Description("Estaba sancionado para este partido: no puede salir como que jugó (la línea que ya tuviera se conserva).")]
    bool Suspended = false,
    global::Atilen.Application.Squads.Suspensions.SuspensionBriefDto? Suspension = null,
    [property: System.ComponentModel.Description("Su dorsal en este partido según el acta oficial; null si aún no está o no sale en ella. No se cambia a mano.")]
    int? OfficialShirtNumber = null,
    [property: System.ComponentModel.Description("Solo para quien escribe el acta y con el acta oficial cerrada: su titularidad, minutos, goles y tarjetas según la federación, para precargar su línea; null si no jugó o no sale en ella.")]
    MatchSheetOfficialLineDto? Official = null);

public sealed record SquadStatsDto(
    SquadSummaryDto Squad,
    int TeamMatchesPlayed,
    int MatchesRecorded,
    IReadOnlyList<SquadPlayerStatsDto> Players);

public sealed record SquadPlayerStatsDto(SquadPlayerDto Player, IndividualStatsDto Stats, TeamImpactDto Impact);

public sealed record SquadInviteDto(
    Guid SquadId,
    string TeamName,
    string CompetitionName,
    string SeasonLabel,
    SquadPlayerDto Player,
    Guid TeamId,
    string? TeamCrestUrl);
