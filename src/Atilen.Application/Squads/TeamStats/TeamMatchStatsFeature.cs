using System.ComponentModel;
using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Matches;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Matches;
using Atilen.Domain.Performances;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Squads.TeamStats;

public sealed record TeamMatchStatsDto(
    [property: Description("Posesión del equipo (0-100); null si no se apuntó.")]
    int? PossessionPct,
    int CornersFor,
    int CornersAgainst,
    int ShotsFor,
    int ShotsAgainst,
    int ShotsOnTargetFor,
    int ShotsOnTargetAgainst,
    int OffsidesFor,
    int OffsidesAgainst,
    int FoulsCommitted,
    int FoulsReceived,
    int SetPieceGoalsFor,
    int SetPieceGoalsAgainst,
    string? Notes,
    DateTimeOffset UpdatedAt,
    [property: Description("Penaltis a favor (lanzados por el equipo) y en contra.")]
    int PenaltiesFor,
    int PenaltiesAgainst,
    [property: Description("Goles de penalti: son parte de los goles a balón parado.")]
    int PenaltyGoalsFor,
    int PenaltyGoalsAgainst,
    int ThrowInsFor,
    int ThrowInsAgainst,
    int GoalKicksFor = 0,
    int GoalKicksAgainst = 0,
    [property: Description("Con qué analizador del vídeo salieron (nombre y versión, p. ej. «Ojeador 1.0.0»), si se volcaron del análisis del vídeo; null si se apuntaron a mano.")]
    string? VideoAnalyzer = null,
    [property: Description("Cuándo se volcaron del vídeo; si UpdatedAt es posterior, se retocaron a mano después.")]
    DateTimeOffset? FromVideoAt = null);

// Lo que envía el cuerpo técnico; «For» es su equipo y «Against» el rival.
public sealed record TeamMatchStatsInput(
    int? PossessionPct,
    int CornersFor,
    int CornersAgainst,
    int ShotsFor,
    int ShotsAgainst,
    int ShotsOnTargetFor,
    int ShotsOnTargetAgainst,
    int OffsidesFor,
    int OffsidesAgainst,
    int FoulsCommitted,
    int FoulsReceived,
    int SetPieceGoalsFor,
    int SetPieceGoalsAgainst,
    string? Notes,
    int PenaltiesFor = 0,
    int PenaltiesAgainst = 0,
    int PenaltyGoalsFor = 0,
    int PenaltyGoalsAgainst = 0,
    int ThrowInsFor = 0,
    int ThrowInsAgainst = 0,
    int GoalKicksFor = 0,
    int GoalKicksAgainst = 0)
{
    public TeamMatchStatsData ToData() => new(
        PossessionPct, CornersFor, CornersAgainst, ShotsFor, ShotsAgainst, ShotsOnTargetFor, ShotsOnTargetAgainst,
        OffsidesFor, OffsidesAgainst, FoulsCommitted, FoulsReceived, SetPieceGoalsFor, SetPieceGoalsAgainst, Notes,
        PenaltiesFor, PenaltiesAgainst, PenaltyGoalsFor, PenaltyGoalsAgainst, ThrowInsFor, ThrowInsAgainst,
        GoalKicksFor, GoalKicksAgainst);

    public static TeamMatchStatsInput From(TeamMatchStats? s) => s is null
        ? new TeamMatchStatsInput(null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null)
        : new TeamMatchStatsInput(
            s.PossessionPct, s.CornersFor, s.CornersAgainst, s.ShotsFor, s.ShotsAgainst, s.ShotsOnTargetFor, s.ShotsOnTargetAgainst,
            s.OffsidesFor, s.OffsidesAgainst, s.FoulsCommitted, s.FoulsReceived, s.SetPieceGoalsFor, s.SetPieceGoalsAgainst, s.Notes,
            s.PenaltiesFor, s.PenaltiesAgainst, s.PenaltyGoalsFor, s.PenaltyGoalsAgainst, s.ThrowInsFor, s.ThrowInsAgainst,
            s.GoalKicksFor, s.GoalKicksAgainst);
}

// Leg: 1 si es la ida contra ese rival y 2 si es la vuelta, por el orden de las jornadas entre los partidos de la
// temporada contra él (tengan datos o no); null si no es ninguno de los dos.
public sealed record TeamMatchStatsRowDto(
    MatchDto Match,
    TeamMatchStatsDto Stats,
    [property: Description("1 = ida y 2 = vuelta contra ese rival, por el orden de las jornadas de la temporada (tengan datos o no); null si no es ninguno de los dos.")]
    int? Leg = null);

// Medias por partido con datos apuntados (la posesión, sobre los partidos en que se apuntó).
public sealed record TeamStatsAveragesDto(
    double? PossessionPct,
    double CornersFor,
    double CornersAgainst,
    double ShotsFor,
    double ShotsAgainst,
    double ShotsOnTargetFor,
    double ShotsOnTargetAgainst,
    double OffsidesFor,
    double OffsidesAgainst,
    double FoulsCommitted,
    double FoulsReceived,
    int SetPieceGoalsFor,
    int SetPieceGoalsAgainst,
    int PenaltiesFor,
    int PenaltiesAgainst,
    int PenaltyGoalsFor,
    int PenaltyGoalsAgainst,
    double ThrowInsFor,
    double ThrowInsAgainst,
    double GoalKicksFor = 0,
    double GoalKicksAgainst = 0);

public sealed record SquadTeamStatsDto(int MatchesRecorded, TeamStatsAveragesDto? Averages, IReadOnlyList<TeamMatchStatsRowDto> Matches);

internal static class TeamMatchStatsMapper
{
    public static TeamMatchStatsDto ToDto(TeamMatchStats s) => new(
        s.PossessionPct, s.CornersFor, s.CornersAgainst, s.ShotsFor, s.ShotsAgainst, s.ShotsOnTargetFor, s.ShotsOnTargetAgainst,
        s.OffsidesFor, s.OffsidesAgainst, s.FoulsCommitted, s.FoulsReceived, s.SetPieceGoalsFor, s.SetPieceGoalsAgainst,
        s.Notes, s.UpdatedAt, s.PenaltiesFor, s.PenaltiesAgainst, s.PenaltyGoalsFor, s.PenaltyGoalsAgainst, s.ThrowInsFor, s.ThrowInsAgainst,
        s.GoalKicksFor, s.GoalKicksAgainst, s.VideoAnalyzer, s.FromVideoAt);

    public static TeamStatsAveragesDto? Averages(IReadOnlyCollection<TeamMatchStats> all)
    {
        if (all.Count == 0) return null;

        double Avg(Func<TeamMatchStats, int> f) => Math.Round(all.Average(f), 2);
        var withPossession = all.Where(s => s.PossessionPct is not null).ToList();

        return new TeamStatsAveragesDto(
            withPossession.Count > 0 ? Math.Round(withPossession.Average(s => s.PossessionPct!.Value), 1) : null,
            Avg(s => s.CornersFor), Avg(s => s.CornersAgainst),
            Avg(s => s.ShotsFor), Avg(s => s.ShotsAgainst),
            Avg(s => s.ShotsOnTargetFor), Avg(s => s.ShotsOnTargetAgainst),
            Avg(s => s.OffsidesFor), Avg(s => s.OffsidesAgainst),
            Avg(s => s.FoulsCommitted), Avg(s => s.FoulsReceived),
            all.Sum(s => s.SetPieceGoalsFor), all.Sum(s => s.SetPieceGoalsAgainst),
            all.Sum(s => s.PenaltiesFor), all.Sum(s => s.PenaltiesAgainst),
            all.Sum(s => s.PenaltyGoalsFor), all.Sum(s => s.PenaltyGoalsAgainst),
            Avg(s => s.ThrowInsFor), Avg(s => s.ThrowInsAgainst),
            Avg(s => s.GoalKicksFor), Avg(s => s.GoalKicksAgainst));
    }
}

public sealed record RecordTeamMatchStatsCommand(Guid SquadId, Guid MatchId, TeamMatchStatsInput Stats) : ICommand<TeamMatchStatsDto>;

internal sealed class RecordTeamMatchStatsValidator : AbstractValidator<RecordTeamMatchStatsCommand>
{
    public RecordTeamMatchStatsValidator()
    {
        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.MatchId).NotEmpty();
        RuleFor(x => x.Stats).NotNull();
        When(x => x.Stats is not null, () =>
        {
            RuleFor(x => x.Stats.PossessionPct).InclusiveBetween(0, 100).When(x => x.Stats.PossessionPct.HasValue);
            RuleFor(x => x.Stats.CornersFor).InclusiveBetween(0, 50);
            RuleFor(x => x.Stats.CornersAgainst).InclusiveBetween(0, 50);
            RuleFor(x => x.Stats.ShotsFor).InclusiveBetween(0, 100);
            RuleFor(x => x.Stats.ShotsAgainst).InclusiveBetween(0, 100);
            RuleFor(x => x.Stats.ShotsOnTargetFor).GreaterThanOrEqualTo(0).LessThanOrEqualTo(x => x.Stats.ShotsFor)
                .WithCatalogMessage(ErrorCode.SheetShotsOnTarget);
            RuleFor(x => x.Stats.ShotsOnTargetAgainst).GreaterThanOrEqualTo(0).LessThanOrEqualTo(x => x.Stats.ShotsAgainst)
                .WithCatalogMessage(ErrorCode.SheetShotsOnTarget);
            RuleFor(x => x.Stats.OffsidesFor).InclusiveBetween(0, 50);
            RuleFor(x => x.Stats.OffsidesAgainst).InclusiveBetween(0, 50);
            RuleFor(x => x.Stats.FoulsCommitted).InclusiveBetween(0, 100);
            RuleFor(x => x.Stats.FoulsReceived).InclusiveBetween(0, 100);
            RuleFor(x => x.Stats.SetPieceGoalsFor).InclusiveBetween(0, 30);
            RuleFor(x => x.Stats.SetPieceGoalsAgainst).InclusiveBetween(0, 30);
            RuleFor(x => x.Stats.PenaltiesFor).InclusiveBetween(0, 20);
            RuleFor(x => x.Stats.PenaltiesAgainst).InclusiveBetween(0, 20);
            RuleFor(x => x.Stats.PenaltyGoalsFor).InclusiveBetween(0, 20);
            RuleFor(x => x.Stats.PenaltyGoalsAgainst).InclusiveBetween(0, 20);
            RuleFor(x => x.Stats.ThrowInsFor).InclusiveBetween(0, 150);
            RuleFor(x => x.Stats.ThrowInsAgainst).InclusiveBetween(0, 150);
            RuleFor(x => x.Stats.GoalKicksFor).InclusiveBetween(0, 100);
            RuleFor(x => x.Stats.GoalKicksAgainst).InclusiveBetween(0, 100);
            RuleFor(x => x.Stats.Notes).MaximumLength(TeamMatchStatsData.MaxNotesLength);
        });
    }
}

internal sealed class RecordTeamMatchStatsHandler(
    ICurrentUser currentUser,
    ICoachStore coaches,
    IClubStore clubs,
    ISquadStore squads,
    IMatchStore matches,
    MatchSheet.MatchSheetWriter writer,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RecordTeamMatchStatsCommand, TeamMatchStatsDto>
{
    public async Task<TeamMatchStatsDto> Handle(RecordTeamMatchStatsCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        var editor = await Resolvers.CurrentEditorAsync(currentUser, coaches, clubs, cancellationToken);

        var match = await matches.GetByIdAsync(command.MatchId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.MatchNotFound, command.MatchId);

        var current = await writer.WriteTeamStatsAsync(squad, match, editor, command.Stats.ToData(), clock.GetUtcNow(), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return TeamMatchStatsMapper.ToDto(current);
    }
}

public sealed record GetSquadTeamStatsQuery(Guid SquadId) : IQuery<SquadTeamStatsDto>;

// Datos del equipo de la temporada, partido a partido y en media: los ve quien puede ver la plantilla.
internal sealed class GetSquadTeamStatsHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IMatchStore matches,
    ITeamStore teams,
    ITeamMatchStatsStore teamStats,
    IClubStore clubs,
    TimeProvider clock) : IQueryHandler<GetSquadTeamStatsQuery, SquadTeamStatsDto>
{
    public async Task<SquadTeamStatsDto> Handle(GetSquadTeamStatsQuery query, CancellationToken cancellationToken)
    {
        var squad = await squads.GetByIdAsync(query.SquadId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.SquadNotFound, query.SquadId);

        await SquadAccess.EnsureCanViewAsync(squad, currentUser, clock, clubs, cancellationToken);

        var all = await teamStats.GetBySquadAsync(squad.Id, cancellationToken);
        var byMatch = all.ToDictionary(s => s.MatchId);
        var season = await matches.GetTeamMatchesAsync(squad.SeasonId, squad.TeamId, cancellationToken);
        var legs = Legs(season, squad.TeamId);
        var teamMatches = season
            .Where(m => byMatch.ContainsKey(m.Id))
            .OrderBy(m => m.KickoffAt)
            .ToList();
        var teamIds = teamMatches.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct();
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id);

        var rows = teamMatches
            .Select(m => new TeamMatchStatsRowDto(MatchMapper.ToDto(m, teamMap), TeamMatchStatsMapper.ToDto(byMatch[m.Id]), legs.GetValueOrDefault(m.Id)))
            .ToList();
        var recorded = teamMatches.Select(m => byMatch[m.Id]).ToList();

        return new SquadTeamStatsDto(rows.Count, TeamMatchStatsMapper.Averages(recorded), rows);
    }

    // Ida y vuelta contra cada rival: los dos primeros partidos de la temporada contra él, por jornada (y, si coincide,
    // por fecha). Cuentan todos, también los que aún no tienen datos, para que la vuelta no pase por ida si la ida no
    // se apuntó.
    internal static Dictionary<Guid, int?> Legs(IEnumerable<Match> season, Guid teamId)
    {
        var legs = new Dictionary<Guid, int?>();
        foreach (var rival in season.GroupBy(m => m.HomeTeamId == teamId ? m.AwayTeamId : m.HomeTeamId))
        {
            var leg = 0;
            foreach (var match in rival.OrderBy(m => m.Matchday).ThenBy(m => m.KickoffAt))
                legs[match.Id] = ++leg <= 2 ? leg : null;
        }
        return legs;
    }
}
