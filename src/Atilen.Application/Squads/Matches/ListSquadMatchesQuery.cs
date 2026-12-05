using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Matches;
using Atilen.Domain.Clubs;
using Atilen.Domain.Matches;
using Atilen.Domain.OfficialSheets;
using Atilen.Domain.Performances;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Squads.Matches;

public sealed record ListSquadMatchesQuery(Guid SquadId) : IQuery<IReadOnlyList<SquadMatchDto>>;

internal sealed class ListSquadMatchesHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IMatchStore matches,
    ITeamStore teams,
    IPerformanceStore performances,
    IClubStore clubs,
    IOfficialSheetStore sheets,
    TimeProvider clock) : IQueryHandler<ListSquadMatchesQuery, IReadOnlyList<SquadMatchDto>>
{
    public async Task<IReadOnlyList<SquadMatchDto>> Handle(ListSquadMatchesQuery query, CancellationToken cancellationToken)
    {
        var squad = await squads.GetByIdAsync(query.SquadId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.SquadNotFound, query.SquadId);

        await SquadAccess.EnsureCanViewAsync(squad, currentUser, clock, clubs, cancellationToken);

        var list = await matches.GetTeamMatchesAsync(squad.SeasonId, squad.TeamId, cancellationToken);

        var teamIds = list.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct();
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id);

        var recorded = await performances.CountBySquadPerMatchAsync(squad.Id, cancellationToken);
        var provisional = await sheets.GetProvisionalMatchIdsAsync(list.Select(m => m.Id), cancellationToken);

        return list
            .OrderBy(m => m.Matchday)
            .ThenBy(m => m.KickoffAt)
            .Select(m => new SquadMatchDto(MatchMapper.ToDto(m, teamMap, provisional), recorded.GetValueOrDefault(m.Id)))
            .ToList();
    }
}
