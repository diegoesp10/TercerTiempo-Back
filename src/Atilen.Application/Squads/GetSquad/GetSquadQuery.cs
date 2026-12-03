using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Competitions;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Squads.GetSquad;

public sealed record GetSquadQuery(Guid SquadId) : IQuery<SquadDetailDto>;

internal sealed class GetSquadHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    ICoachStore coaches,
    IPlayerStore players,
    ITeamStore teams,
    ICompetitionStore competitions,
    IInjuryStore injuries,
    IClubStore clubs,
    TimeProvider clock) : IQueryHandler<GetSquadQuery, SquadDetailDto>
{
    public async Task<SquadDetailDto> Handle(GetSquadQuery query, CancellationToken cancellationToken)
    {
        var squad = await squads.GetByIdAsync(query.SquadId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.SquadNotFound, query.SquadId);

        await SquadAccess.EnsureCanViewAsync(squad, currentUser, clock, clubs, cancellationToken);

        return await SquadMapper.ToDetailAsync(squad, currentUser, clock, coaches, players, teams, competitions, injuries, clubs, cancellationToken);
    }
}
