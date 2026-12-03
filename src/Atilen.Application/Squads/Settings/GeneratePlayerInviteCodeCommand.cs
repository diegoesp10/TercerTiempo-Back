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

public sealed record GeneratePlayerInviteCodeCommand(Guid SquadId, Guid SquadPlayerId) : ICommand<SquadDetailDto>;

internal sealed class GeneratePlayerInviteCodeValidator : AbstractValidator<GeneratePlayerInviteCodeCommand>
{
    public GeneratePlayerInviteCodeValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.SquadPlayerId).NotEmpty();
    }
}

internal sealed class GeneratePlayerInviteCodeHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    ICoachStore coaches,
    IPlayerStore players,
    ITeamStore teams,
    ICompetitionStore competitions,
    IInjuryStore injuries,
    IClubStore clubs,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<GeneratePlayerInviteCodeCommand, SquadDetailDto>
{
    public async Task<SquadDetailDto> Handle(GeneratePlayerInviteCodeCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);

        squad.GeneratePlayerInviteCode(command.SquadPlayerId);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await SquadMapper.ToDetailAsync(squad, currentUser, clock, coaches, players, teams, competitions, injuries, clubs, cancellationToken);
    }
}
