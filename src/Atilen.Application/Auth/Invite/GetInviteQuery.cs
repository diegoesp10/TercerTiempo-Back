using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Players.Invites;
using Atilen.Application.Squads;
using Atilen.Domain.Competitions;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Auth.Invite;

public sealed record GetInviteQuery(string InviteCode) : IQuery<SquadInviteDto>;

internal sealed class GetInviteHandler(ISquadStore squads, ITeamStore teams, ICompetitionStore competitions)
    : IQueryHandler<GetInviteQuery, SquadInviteDto>
{
    public async Task<SquadInviteDto> Handle(GetInviteQuery query, CancellationToken cancellationToken) =>
        await InviteLookup.DescribeAsync(await InviteLookup.FindAsync(query.InviteCode, squads, cancellationToken), teams, competitions, cancellationToken);
}
