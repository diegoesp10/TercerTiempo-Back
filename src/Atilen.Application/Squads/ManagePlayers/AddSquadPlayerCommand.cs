using System.ComponentModel;
using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;

namespace Atilen.Application.Squads.ManagePlayers;

public sealed record AddSquadPlayerCommand(
    Guid SquadId,
    [property: Description("Nombre y apellidos del jugador.")]
    string FullName,
    [property: Description("Obligatoria: Goalkeeper, Defender, Midfielder o Forward.")]
    Position? Position,
    [property: Description("Opcional, 1-99.")]
    int? ShirtNumber) : ICommand<SquadPlayerDto>;

internal sealed class AddSquadPlayerValidator : AbstractValidator<AddSquadPlayerCommand>
{
    public AddSquadPlayerValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Position).NotNull().WithCatalogMessage(ErrorCode.PlayerPositionRequired).IsInEnum();
        RuleFor(x => x.ShirtNumber).InclusiveBetween(1, 99).When(x => x.ShirtNumber.HasValue);
    }
}

internal sealed class AddSquadPlayerHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    Injuries.InjuryCarryOver carryOver,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<AddSquadPlayerCommand, SquadPlayerDto>
{
    public async Task<SquadPlayerDto> Handle(AddSquadPlayerCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);

        var player = squad.AddPlayer(command.FullName, command.Position, command.ShirtNumber, null, clock.GetUtcNow());
        // Si viene de la temporada anterior del club con una lesión abierta, la trae.
        await carryOver.IntoAsync(squad, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return SquadMapper.ToPlayerDto(player, null);
    }
}
