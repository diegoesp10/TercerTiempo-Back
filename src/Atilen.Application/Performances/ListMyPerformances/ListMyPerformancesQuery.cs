using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Matches;
using Atilen.Domain.Matches;
using Atilen.Domain.Performances;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Performances.ListMyPerformances;

public sealed record ListMyPerformancesQuery : IQuery<IReadOnlyList<PerformanceWithMatchDto>>;

internal sealed class ListMyPerformancesHandler(
    ICurrentUser currentUser,
    IPlayerStore players,
    ISquadStore squads,
    IMatchStore matches,
    ITeamStore teams,
    IPerformanceStore performances) : IQueryHandler<ListMyPerformancesQuery, IReadOnlyList<PerformanceWithMatchDto>>
{
    public async Task<IReadOnlyList<PerformanceWithMatchDto>> Handle(ListMyPerformancesQuery query, CancellationToken cancellationToken)
    {
        var player = await Resolvers.CurrentPlayerAsync(currentUser, players, cancellationToken);

        var squad = await squads.GetByPlayerAsync(player.Id, cancellationToken);
        if (squad?.PlayerEntryOf(player.Id) is not { } entry)
            return [];

        var mine = await performances.GetBySquadPlayerAsync(entry.Id, cancellationToken);
        if (mine.Count == 0) return [];

        var matchMap = (await matches.GetBySeasonAsync(squad.SeasonId, cancellationToken)).ToDictionary(m => m.Id);
        var teamIds = matchMap.Values.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct();
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id);

        return mine
            .Where(p => matchMap.ContainsKey(p.MatchId))
            .Select(p => new PerformanceWithMatchDto(
                PerformanceMapper.ToDto(p, entry),
                MatchMapper.ToDto(matchMap[p.MatchId], teamMap)))
            .OrderByDescending(x => x.Match.KickoffAt)
            .ToList();
    }
}
