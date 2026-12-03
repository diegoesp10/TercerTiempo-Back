using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Performances;
using Atilen.Domain.Clubs;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Matches;
using Atilen.Domain.Performances;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;

namespace Atilen.Application.Squads.ManagePlayers;

public sealed record UpdateSquadPlayerCommand(
    Guid SquadId,
    Guid SquadPlayerId,
    string FullName,
    Position? Position,
    int? ShirtNumber) : ICommand<SquadPlayerDto>;

internal sealed class UpdateSquadPlayerValidator : AbstractValidator<UpdateSquadPlayerCommand>
{
    public UpdateSquadPlayerValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.SquadPlayerId).NotEmpty();
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Position).NotNull().WithCatalogMessage(ErrorCode.PlayerPositionRequired).IsInEnum();
        RuleFor(x => x.ShirtNumber).InclusiveBetween(1, 99).When(x => x.ShirtNumber.HasValue);
    }
}

internal sealed class UpdateSquadPlayerHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    IPlayerStore players,
    IMatchStore matches,
    IPerformanceStore performances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<UpdateSquadPlayerCommand, SquadPlayerDto>
{
    public async Task<SquadPlayerDto> Handle(UpdateSquadPlayerCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);

        var previousPosition = squad.GetPlayer(command.SquadPlayerId).Position;
        squad.UpdatePlayer(command.SquadPlayerId, command.FullName, command.Position!.Value, command.ShirtNumber);

        // La nota depende de la posición: si cambia, se recalculan sus actas.
        if (previousPosition != command.Position)
        {
            var lines = await performances.GetBySquadPlayerAsync(command.SquadPlayerId, cancellationToken);
            await RatingRecalculator.RecalculateAsync(lines, [squad], matches, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var player = squad.GetPlayer(command.SquadPlayerId);
        var linked = player.PlayerId is { } id
            ? (await players.GetByIdsAsync([id], cancellationToken)).ToDictionary(p => p.Id)
            : null;

        return SquadMapper.ToPlayerDto(player, linked);
    }
}
