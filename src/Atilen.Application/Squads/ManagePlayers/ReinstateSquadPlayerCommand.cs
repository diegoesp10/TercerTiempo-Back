using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Squads;

namespace Atilen.Application.Squads.ManagePlayers;

public sealed record ReinstateSquadPlayerCommand(Guid SquadId, Guid SquadPlayerId) : ICommand<SquadPlayerDto>;

internal sealed class ReinstateSquadPlayerValidator : AbstractValidator<ReinstateSquadPlayerCommand>
{
    public ReinstateSquadPlayerValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.SquadPlayerId).NotEmpty();
    }
}

// Deshace una baja: la ficha vuelve con su historial y, si tenía la cuenta vinculada, el jugador recupera el acceso. No
// si con esa cuenta juega ya en otra plantilla (una cuenta, una plantilla).
internal sealed class ReinstateSquadPlayerHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ReinstateSquadPlayerCommand, SquadPlayerDto>
{
    public async Task<SquadPlayerDto> Handle(ReinstateSquadPlayerCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        var entry = squad.GetPlayer(command.SquadPlayerId);

        if (!entry.IsActive && entry.PlayerId is { } playerId
            && await squads.GetByPlayerAsync(playerId, cancellationToken) is { } other && other.Id != squad.Id)
            throw new ConflictException(ErrorCode.SquadPlayerInOtherSquad, entry.FullName);

        var player = squad.ReinstatePlayer(command.SquadPlayerId);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SquadMapper.ToPlayerDto(player, null);
    }
}
