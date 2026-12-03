using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Players.Invites;
using Atilen.Application.Squads;
using Atilen.Domain.Competitions;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Players.GetInvite;

public sealed record GetSquadInviteQuery(string InviteCode) : IQuery<SquadInviteDto>;

internal sealed class GetSquadInviteHandler(
    ICurrentUser currentUser,
    IPlayerStore players,
    ISquadStore squads,
    ITeamStore teams,
    ICompetitionStore competitions) : IQueryHandler<GetSquadInviteQuery, SquadInviteDto>
{
    public async Task<SquadInviteDto> Handle(GetSquadInviteQuery query, CancellationToken cancellationToken)
    {
        var player = await Resolvers.CurrentPlayerAsync(currentUser, players, cancellationToken);
        if (await squads.GetByPlayerAsync(player.Id, cancellationToken) is not null)
            throw new ConflictException(ErrorCode.PlayerAlreadyInSquad);

        var match = await InviteLookup.FindAsync(query.InviteCode, squads, cancellationToken);
        return await InviteLookup.DescribeAsync(match, teams, competitions, cancellationToken);
    }
}
