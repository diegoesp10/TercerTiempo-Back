using System.ComponentModel;
using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Squads.Suspensions;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common;
using Atilen.Domain.Competitions;
using Atilen.Domain.Matches;
using Atilen.Domain.OfficialSheets;
using Atilen.Domain.Performances;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Trainings;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Squads.MatchSheet;

public sealed record MatchSheetEntryInput(
    Guid SquadPlayerId,
    [property: Description("false si no jugó o no fue convocado: se borra su línea si existía.")]
    bool Played,
    bool Started,
    [property: Description("0-120.")]
    int MinutesPlayed,
    int Goals,
    int Assists,
    int Shots,
    [property: Description("No puede superar los tiros totales.")]
    int ShotsOnTarget,
    int KeyPasses,
    int Tackles,
    int Interceptions,
    int Saves,
    [property: Description("0-2; con 2 amarillas hay que marcar la roja.")]
    int YellowCards,
    bool RedCard,
    [property: Description("Opcional, máximo 1000 caracteres.")]
    string? Notes,
    [property: Description("Faltas cometidas.")]
    int Fouls = 0,
    [property: Description("Pérdidas de balón.")]
    int BallLosses = 0,
    [property: Description("Recuperaciones de balón.")]
    int Recoveries = 0,
    [property: Description("Pases completados; no pueden superar los intentados.")]
    int PassesCompleted = 0,
    [property: Description("Pases intentados.")]
    int PassesAttempted = 0,
    [property: Description("Despejes: balones que aleja de su área o de su campo sin buscar a un compañero.")]
    int Clearances = 0)
{
    public PerformanceStats ToStats() => new(
        Started, MinutesPlayed, Goals, Assists, Shots, ShotsOnTarget, KeyPasses,
        Tackles, Interceptions, Saves, YellowCards, RedCard, Notes, Fouls,
        BallLosses, Recoveries, PassesCompleted, PassesAttempted, Clearances);

    public static MatchSheetEntryInput From(PlayerMatchPerformance p) => new(
        p.SquadPlayerId, true, p.Started, p.MinutesPlayed, p.Goals, p.Assists, p.Shots, p.ShotsOnTarget, p.KeyPasses,
        p.Tackles, p.Interceptions, p.Saves, p.YellowCards, p.RedCard, p.Notes, p.Fouls,
        p.BallLosses, p.Recoveries, p.PassesCompleted, p.PassesAttempted, p.Clearances);
}

public sealed record RecordMatchSheetCommand(Guid SquadId, Guid MatchId, IReadOnlyList<MatchSheetEntryInput> Entries) : ICommand<MatchSheetDto>;

internal sealed class RecordMatchSheetValidator : AbstractValidator<RecordMatchSheetCommand>
{
    public RecordMatchSheetValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.MatchId).NotEmpty();
        RuleFor(x => x.Entries).NotNull();
        RuleFor(x => x.Entries)
            .Must(entries => entries.Select(e => e.SquadPlayerId).Distinct().Count() == entries.Count)
            .When(x => x.Entries is not null)
            .WithCatalogMessage(ErrorCode.SheetDuplicatePlayer);
        RuleForEach(x => x.Entries).ChildRules(entry =>
        {
            entry.RuleFor(e => e.SquadPlayerId).NotEmpty();
            entry.When(e => e.Played, () =>
            {
                entry.RuleFor(e => e.MinutesPlayed).InclusiveBetween(0, PerformanceStats.MaxMinutes);
                entry.RuleFor(e => e.Goals).GreaterThanOrEqualTo(0);
                entry.RuleFor(e => e.Assists).GreaterThanOrEqualTo(0);
                entry.RuleFor(e => e.Shots).GreaterThanOrEqualTo(0);
                entry.RuleFor(e => e.ShotsOnTarget).GreaterThanOrEqualTo(0).LessThanOrEqualTo(e => e.Shots)
                    .WithCatalogMessage(ErrorCode.SheetShotsOnTarget);
                entry.RuleFor(e => e.KeyPasses).GreaterThanOrEqualTo(0);
                entry.RuleFor(e => e.Tackles).GreaterThanOrEqualTo(0);
                entry.RuleFor(e => e.Interceptions).GreaterThanOrEqualTo(0);
                entry.RuleFor(e => e.Saves).GreaterThanOrEqualTo(0);
                entry.RuleFor(e => e.YellowCards).InclusiveBetween(0, 2);
                entry.RuleFor(e => e.Fouls).InclusiveBetween(0, 30);
                entry.RuleFor(e => e.BallLosses).InclusiveBetween(0, 200);
                entry.RuleFor(e => e.Recoveries).InclusiveBetween(0, 200);
                entry.RuleFor(e => e.Clearances).InclusiveBetween(0, 200);
                entry.RuleFor(e => e.PassesAttempted).InclusiveBetween(0, 300);
                entry.RuleFor(e => e.PassesCompleted).GreaterThanOrEqualTo(0).LessThanOrEqualTo(e => e.PassesAttempted)
                    .WithCatalogMessage(ErrorCode.SheetPassesCompleted);
                entry.RuleFor(e => e.Notes).MaximumLength(PerformanceStats.MaxNotesLength);
            });
        });
    }
}

internal sealed class RecordMatchSheetHandler(
    ICurrentUser currentUser,
    ICoachStore coaches,
    IClubStore clubs,
    ISquadStore squads,
    IMatchStore matches,
    ITeamStore teams,
    ICompetitionStore competitions,
    IPlayerStore players,
    IPerformanceStore performances,
    ITeamMatchStatsStore teamStats,
    MatchSheetWriter writer,
    IUnitOfWork unitOfWork,
    ICallUpStore callUps,
    SuspensionReader suspensions,
    IOfficialSheetStore sheets,
    TimeProvider clock) : ICommandHandler<RecordMatchSheetCommand, MatchSheetDto>
{
    public async Task<MatchSheetDto> Handle(RecordMatchSheetCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        var editor = await Resolvers.CurrentEditorAsync(currentUser, coaches, clubs, cancellationToken);

        var match = await matches.GetByIdAsync(command.MatchId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.MatchNotFound, command.MatchId);

        await writer.WriteLinesAsync(squad, match, editor, command.Entries, clock.GetUtcNow(), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await MatchSheetBuilder.BuildAsync(squad, match, currentUser, clock, teams, competitions, players, performances, teamStats, clubs, callUps,
            await suspensions.LoadAsync(squad, cancellationToken), sheets, cancellationToken);
    }
}
