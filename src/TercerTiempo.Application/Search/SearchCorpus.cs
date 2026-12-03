using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;

namespace TercerTiempo.Application.Search;

// Lo que entra en el buscador, leído de la base de datos de una vez: ligas, equipos, clubes con cuenta, jugadores de
// las plantillas publicadas y partidos de las temporadas en curso, y las plantillas internas (que solo se enseñan a
// quien puede verlas).
public sealed record SearchCorpus(
    IReadOnlyList<CorpusCompetition> Competitions,
    IReadOnlyList<CorpusTeam> Teams,
    IReadOnlyList<CorpusClub> Clubs,
    IReadOnlyList<CorpusPlayer> Players,
    IReadOnlyList<CorpusMatch> Matches,
    IReadOnlyList<CorpusSquad> Squads,
    // Árbitros con los partidos en que figuran (solo los ven clubes y cuerpos técnicos).
    IReadOnlyList<CorpusReferee>? Referees = null,
    // Cuerpo técnico con perfil (entrenadores, segundos, delegados, fisios...) y los equipos en que está o ha estado.
    IReadOnlyList<CorpusCoach>? Coaches = null);

// VerifiedAt (también en jugadores): desde cuándo está verificada su cuenta; null si no lo está o no tiene.
public sealed record CorpusCoach(Guid Id, string Name, string? PhotoUrl, IReadOnlyList<CorpusCoachTeam> Teams, DateTimeOffset? VerifiedAt = null);

// Current: el nombramiento está vigente hoy.
public sealed record CorpusCoachTeam(Guid TeamId, StaffRole Role, bool Current, DateOnly ValidUntil);

public sealed record CorpusCompetition(
    Guid Id, string Name, string Category, string? Group, string Region, int Tier, int SortOrder,
    Guid? SeasonId, string? SeasonLabel, int Teams, int Matchdays, int Played);

// CompetitionId: la liga en la que juega esta temporada (null si no aparece en ninguna en curso).
public sealed record CorpusTeam(Guid Id, string Name, string ShortName, string? CrestUrl, Guid? CompetitionId, int? Position, int? Points);

// VerifiedAt: desde cuándo está verificado el club (null si no lo está).
public sealed record CorpusClub(Guid Id, string Name, IReadOnlyList<Guid> TeamIds, DateTimeOffset? VerifiedAt = null);

// Category y Assistant: la categoría y la función en que más ha pitado.
public sealed record CorpusReferee(Guid Id, string Name, int Matches, string? Category = null, bool Assistant = false);

public sealed record CorpusPlayer(Guid EntryId, Guid TeamId, string FullName, Position? Position, string? PhotoUrl, DateTimeOffset? VerifiedAt = null);

public sealed record CorpusMatch(
    Guid Id, Guid CompetitionId, int Matchday, Guid HomeTeamId, Guid AwayTeamId, DateTimeOffset KickoffAt, MatchStatus Status, int? HomeGoals, int? AwayGoals);

public sealed record CorpusSquad(Guid Id, Guid TeamId, string SeasonLabel, IReadOnlyList<CorpusSquadPlayer> Players);

public sealed record CorpusSquadPlayer(Guid Id, string FullName, Position? Position, int? ShirtNumber, Guid? RosterEntryId, string? PhotoUrl, DateTimeOffset? VerifiedAt = null);

public interface ISearchCorpusSource
{
    Task<SearchCorpus> LoadAsync(CancellationToken cancellationToken);
}
