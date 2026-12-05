using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Coaches;
using Atilen.Domain.Competitions;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Squads.ListMySquads;

public sealed record ListMySquadsQuery : IQuery<IReadOnlyList<SquadSummaryDto>>;

internal sealed class ListMySquadsHandler(
    ICurrentUser currentUser,
    ICoachStore coaches,
    ISquadStore squads,
    ITeamStore teams,
    ICompetitionStore competitions,
    TimeProvider clock) : IQueryHandler<ListMySquadsQuery, IReadOnlyList<SquadSummaryDto>>
{
    public async Task<IReadOnlyList<SquadSummaryDto>> Handle(ListMySquadsQuery query, CancellationToken cancellationToken)
    {
        var coach = await Resolvers.CurrentCoachAsync(currentUser, coaches, cancellationToken);

        var mine = await squads.GetByCoachAsync(coach.Id, SquadAccess.Today(clock), cancellationToken);
        return await SquadMapper.ToSummariesAsync(mine, coach.Id, clock, teams, competitions, cancellationToken);
    }
}
