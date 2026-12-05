using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Alerts;
using Atilen.Domain.Clubs;
using Atilen.Domain.Common;
using Atilen.Domain.Squads;

namespace Atilen.Application.Squads.ManagePlayers;

public sealed record RemoveSquadPlayerCommand(Guid SquadId, Guid SquadPlayerId) : ICommand<SquadPlayerDto>;

internal sealed class RemoveSquadPlayerValidator : AbstractValidator<RemoveSquadPlayerCommand>
{
    public RemoveSquadPlayerValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.SquadPlayerId).NotEmpty();
    }
}

// La ficha se queda en la plantilla, en «De baja», con todo lo que hizo antes. Desde ese día ya no entra en nada nuevo
// (convocatorias, entrenamientos, actas) y los avisos que tenía abiertos de entrenamientos y convocatorias se cierran:
// enlazan a páginas que ya no puede abrir.
internal sealed class RemoveSquadPlayerHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    IAlertStore alerts,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RemoveSquadPlayerCommand, SquadPlayerDto>
{
    private static readonly AlertKind[] SquadAlerts = [AlertKind.TrainingCall, AlertKind.MatchCallUp, AlertKind.MatchNotCalledUp];

    public async Task<SquadPlayerDto> Handle(RemoveSquadPlayerCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        var now = clock.GetUtcNow();

        squad.RemovePlayer(command.SquadPlayerId, now);
        var player = squad.GetPlayer(command.SquadPlayerId);
        if (player.PlayerId is { } playerId)
            foreach (var alert in await alerts.GetOpenByKeyPrefixAsync(string.Empty, [playerId], [], null, cancellationToken))
                if (SquadAlerts.Contains(alert.Kind))
                    alert.Resolve(now);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SquadMapper.ToPlayerDto(player, null);
    }
}
