using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Standings;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Teams.ListTeams;

public sealed record ListTeamsQuery(Guid CompetitionId) : IQuery<IReadOnlyList<TeamSummaryDto>>;

internal sealed class ListTeamsHandler(
    ICompetitionStore competitions,
    IStandingStore standings,
    ITeamStore teams,
    IClubStore clubs,
    Seasons.ISeasonContext seasons) : IQueryHandler<ListTeamsQuery, IReadOnlyList<TeamSummaryDto>>
{
    public async Task<IReadOnlyList<TeamSummaryDto>> Handle(ListTeamsQuery query, CancellationToken cancellationToken)
    {
        var competition = await competitions.GetByIdAsync(query.CompetitionId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.CompetitionNotFound, query.CompetitionId);

        if (Resolvers.SeasonFor(competition, await seasons.SelectedAsync(cancellationToken)) is not { } season)
            return [];

        var table = (await standings.GetBySeasonAsync(season.Id, cancellationToken)).ToDictionary(s => s.TeamId);
        var seasonTeams = await teams.GetBySeasonAsync(season.Id, cancellationToken);
        var verified = await clubs.GetVerifiedSinceByTeamAsync(seasonTeams.Select(t => t.Id), cancellationToken);

        return seasonTeams
            .Select(team =>
            {
                var standing = table.GetValueOrDefault(team.Id);
                return new TeamSummaryDto(
                    team.Id, team.Name, team.ShortName, team.CrestLink(),
                    competition.Id, competition.Name,
                    standing?.Position, standing?.Played, standing?.Points,
                    verified.TryGetValue(team.Id, out var since) ? since : null);
            })
            .OrderBy(t => t.Position ?? int.MaxValue)
            .ThenBy(t => t.Name)
            .ToList();
    }
}
