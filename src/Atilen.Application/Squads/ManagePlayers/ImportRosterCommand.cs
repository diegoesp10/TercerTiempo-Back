using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common;
using Atilen.Domain.Competitions;
using Atilen.Domain.Matches;
using Atilen.Domain.Performances;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Squads.ManagePlayers;

public sealed record ImportRosterCommand(Guid SquadId) : ICommand<SquadDetailDto>;

internal sealed class ImportRosterValidator : AbstractValidator<ImportRosterCommand>
{
    public ImportRosterValidator() => RuleFor(x => x.SquadId).NotEmpty();
}

internal sealed class ImportRosterHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    ICoachStore coaches,
    IPlayerStore players,
    ITeamStore teams,
    ICompetitionStore competitions,
    IInjuryStore injuries,
    IClubStore clubs,
    IPerformanceStore performances,
    IMatchStore matches,
    Injuries.InjuryCarryOver carryOver,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ImportRosterCommand, SquadDetailDto>
{
    public async Task<SquadDetailDto> Handle(ImportRosterCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        var completed = SquadOpening.ImportRoster(squad, await teams.GetRosterAsync(squad.TeamId, squad.SeasonId, cancellationToken), clock.GetUtcNow());
        await SquadRosterReconciliation.RecalculateRatingsAsync(squad, completed, performances, matches, cancellationToken);
        await carryOver.IntoAsync(squad, cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await SquadMapper.ToDetailAsync(squad, currentUser, clock, coaches, players, teams, competitions, injuries, clubs, cancellationToken);
    }
}
