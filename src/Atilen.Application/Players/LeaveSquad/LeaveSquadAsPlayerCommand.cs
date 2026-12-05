using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Common;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Players.LeaveSquad;

public sealed record LeaveSquadAsPlayerCommand : ICommand<PlayerDto>;

internal sealed class LeaveSquadAsPlayerHandler(
    ICurrentUser currentUser,
    IPlayerStore players,
    ISquadStore squads,
    IUnitOfWork unitOfWork) : ICommandHandler<LeaveSquadAsPlayerCommand, PlayerDto>
{
    public async Task<PlayerDto> Handle(LeaveSquadAsPlayerCommand command, CancellationToken cancellationToken)
    {
        var player = await Resolvers.CurrentPlayerAsync(currentUser, players, cancellationToken);

        var squad = await squads.GetByPlayerAsync(player.Id, cancellationToken)
            ?? throw new ConflictException(ErrorCode.PlayerNotInSquad);

        squad.UnlinkPlayer(player.Id);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return PlayerMapper.ToDto(player, null, null, null, null);
    }
}
