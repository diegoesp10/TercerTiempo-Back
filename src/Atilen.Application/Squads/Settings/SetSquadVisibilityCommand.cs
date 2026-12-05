using System.ComponentModel;
using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common;
using Atilen.Domain.Competitions;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Squads.Settings;

public sealed record SetSquadVisibilityCommand(
    Guid SquadId,
    [property: Description("Private (solo cuerpo técnico y jugadores vinculados) o Public (cualquiera).")]
    SquadVisibility Visibility) : ICommand<SquadDetailDto>;

internal sealed class SetSquadVisibilityValidator : AbstractValidator<SetSquadVisibilityCommand>
{
    public SetSquadVisibilityValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.Visibility).IsInEnum();
    }
}

internal sealed class SetSquadVisibilityHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    ICoachStore coaches,
    IPlayerStore players,
    ITeamStore teams,
    ICompetitionStore competitions,
    IInjuryStore injuries,
    IClubStore clubs,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<SetSquadVisibilityCommand, SquadDetailDto>
{
    public async Task<SquadDetailDto> Handle(SetSquadVisibilityCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForGrantingAccessAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);

        squad.SetVisibility(command.Visibility);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await SquadMapper.ToDetailAsync(squad, currentUser, clock, coaches, players, teams, competitions, injuries, clubs, cancellationToken);
    }
}
