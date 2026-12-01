using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Seasons;
using TercerTiempo.Application.Teams;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Trainings;

public sealed record ClubAgendaTeamDto(
    Guid TeamId,
    string TeamName,
    string TeamShortName,
    string? CrestUrl,
    [property: Description("La plantilla del equipo en la temporada que se está viendo; null si aún no se ha abierto (entonces no tiene agenda).")]
    Guid? SquadId);

public sealed record ClubAgendaItemDto(
    Guid TeamId,
    Guid SquadId,
    [property: Description("El evento tal como sale en la agenda de esa plantilla: entrenamiento o partido, con su convocatoria.")]
    SquadAgendaItemDto Event);

public sealed record ClubAgendaDto(
    string? SeasonLabel,
    [property: Description("Los equipos del club, en el orden en que se vincularon, con su plantilla de la temporada.")]
    IReadOnlyList<ClubAgendaTeamDto> Teams,
    [property: Description("Los eventos de todas las plantillas, por orden. Un partido entre dos equipos del club sale una vez por equipo.")]
    IReadOnlyList<ClubAgendaItemDto> Items);

public sealed record GetClubAgendaQuery(DateOnly From, DateOnly To, Guid? TeamId = null) : IQuery<ClubAgendaDto>;

// La agenda de todo el club: la de cada plantilla de sus equipos en la temporada que se está viendo, junta y por orden.
// Solo la cuenta de club y con su licencia vigente. Cada plantilla se lee con la misma consulta que su propia agenda, así
// el club ve aquí exactamente lo que vería entrando en cada una (borradores de convocatoria y bajas incluidos).
internal sealed class GetClubAgendaHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ITeamStore teams,
    ICompetitionStore competitions,
    ISquadStore squads,
    ISeasonContext seasons,
    ILicenseGate licenses,
    IQueryHandler<GetSquadAgendaQuery, IReadOnlyList<SquadAgendaItemDto>> squadAgenda,
    TimeProvider clock) : IQueryHandler<GetClubAgendaQuery, ClubAgendaDto>
{
    public async Task<ClubAgendaDto> Handle(GetClubAgendaQuery query, CancellationToken cancellationToken)
    {
        TrainingClock.EnsureRange(query.From, query.To);
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
        if (!(await licenses.EnsureForClubAsync(club, cancellationToken)).IsActiveOn(SquadAccess.Today(clock)))
            throw new ForbiddenException(ErrorCode.ClubAgendaLicenseRequired);
        if (query.TeamId is { } only && !club.Manages(only))
            throw new ForbiddenException(ErrorCode.ClubTeamNotLinked);

        var year = await seasons.SelectedAsync(cancellationToken);
        var teamList = await TeamsAsync(club, year, cancellationToken);

        var items = new List<ClubAgendaItemDto>();
        foreach (var team in teamList.Where(t => t.SquadId is not null && (query.TeamId is null || t.TeamId == query.TeamId)))
        {
            var squadId = team.SquadId!.Value;
            var events = await squadAgenda.Handle(new GetSquadAgendaQuery(squadId, query.From, query.To), cancellationToken);
            items.AddRange(events.Select(e => new ClubAgendaItemDto(team.TeamId, squadId, e)));
        }

        var order = teamList.Select((t, i) => (t.TeamId, i)).ToDictionary(x => x.TeamId, x => x.i);
        return new ClubAgendaDto(
            year?.Label,
            teamList,
            items.OrderBy(i => i.Event.StartsAt).ThenBy(i => i.Event.Kind).ThenBy(i => order[i.TeamId]).ToList());
    }

    // Los equipos del club con la plantilla de la temporada de su liga que se está viendo, como en el panel del club.
    private async Task<IReadOnlyList<ClubAgendaTeamDto>> TeamsAsync(Club club, SeasonYear? year, CancellationToken cancellationToken)
    {
        var ids = club.Teams.OrderBy(t => t.AddedAt).Select(t => t.TeamId).ToList();
        if (ids.Count == 0) return [];

        var teamMap = (await teams.GetByIdsAsync(ids, cancellationToken)).ToDictionary(t => t.Id);
        var competitionByTeam = await competitions.GetByTeamsAsync(ids, year?.Id, cancellationToken);
        var seasonByTeam = ids
            .Select(id => (Id: id, Season: competitionByTeam.TryGetValue(id, out var c) ? Resolvers.SeasonFor(c, year) : null))
            .Where(x => x.Season is not null)
            .ToDictionary(x => x.Id, x => x.Season!.Id);
        var squadByTeam = seasonByTeam.Count == 0
            ? new Dictionary<Guid, Guid>()
            : (await squads.GetRefsAsync(seasonByTeam.Keys, seasonByTeam.Values, cancellationToken))
                .Where(s => seasonByTeam.TryGetValue(s.TeamId, out var seasonId) && seasonId == s.SeasonId)
                .GroupBy(s => s.TeamId)
                .ToDictionary(g => g.Key, g => g.First().Id);

        return ids
            .Where(teamMap.ContainsKey)
            .Select(id =>
            {
                var team = teamMap[id];
                return new ClubAgendaTeamDto(team.Id, team.Name, team.ShortName, team.CrestLink(), squadByTeam.TryGetValue(id, out var squadId) ? squadId : null);
            })
            .ToList();
    }
}
