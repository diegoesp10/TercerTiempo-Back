using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Competitions;
using Atilen.Domain.Matches;
using Atilen.Domain.OfficialSheets;
using Atilen.Domain.Teams;

namespace Atilen.Application.Matches.ListTeamMatches;

public sealed record ListTeamMatchesQuery(Guid TeamId) : IQuery<IReadOnlyList<MatchDto>>;

internal sealed class ListTeamMatchesHandler(
    ICompetitionStore competitions,
    IMatchStore matches,
    ITeamStore teams,
    IOfficialSheetStore sheets,
    Seasons.ISeasonContext seasons) : IQueryHandler<ListTeamMatchesQuery, IReadOnlyList<MatchDto>>
{
    public async Task<IReadOnlyList<MatchDto>> Handle(ListTeamMatchesQuery query, CancellationToken cancellationToken)
    {
        var (_, season) = await Resolvers.SeasonOfTeamAsync(competitions, seasons, query.TeamId, cancellationToken);

        var list = await matches.GetTeamMatchesAsync(season.Id, query.TeamId, cancellationToken);

        var teamIds = list.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct();
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id);
        var provisional = await sheets.GetProvisionalMatchIdsAsync(list.Select(m => m.Id), cancellationToken);

        return list
            .OrderBy(m => m.Matchday)
            .ThenBy(m => m.KickoffAt)
            .Select(m => MatchMapper.ToDto(m, teamMap, provisional))
            .ToList();
    }
}
