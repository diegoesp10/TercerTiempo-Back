using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Matches;
using Atilen.Domain.Clubs;
using Atilen.Domain.Competitions;
using Atilen.Domain.Matches;
using Atilen.Domain.Performances;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Squads.Charts;

public sealed record GetSquadTimelineQuery(Guid SquadId) : IQuery<SquadTimelineDto>;

internal sealed class GetSquadTimelineHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IMatchStore matches,
    ITeamStore teams,
    ICompetitionStore competitions,
    IPerformanceStore performances,
    IClubStore clubs,
    TimeProvider clock) : IQueryHandler<GetSquadTimelineQuery, SquadTimelineDto>
{
    public async Task<SquadTimelineDto> Handle(GetSquadTimelineQuery query, CancellationToken cancellationToken)
    {
        var squad = await squads.GetByIdAsync(query.SquadId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.SquadNotFound, query.SquadId);

        await SquadAccess.EnsureCanViewAsync(squad, currentUser, clock, clubs, cancellationToken);

        var summary = await SquadMapper.ToSummaryAsync(squad, currentUser.CoachId, clock, teams, competitions, cancellationToken);

        var played = (await matches.GetTeamMatchesAsync(squad.SeasonId, squad.TeamId, cancellationToken))
            .Where(m => m.Status == MatchStatus.Played)
            .OrderBy(m => m.KickoffAt)
            .ToList();

        var byMatch = (await performances.GetBySquadAsync(squad.Id, cancellationToken)).ToLookup(p => p.MatchId);
        var names = squad.Players.ToDictionary(p => p.Id, p => p.FullName);

        var teamIds = played.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct();
        var teamMap = (await teams.GetByIdsAsync(teamIds, cancellationToken)).ToDictionary(t => t.Id);

        var cumulative = 0;
        var points = new List<SquadTimelinePointDto>(played.Count);

        foreach (var match in played)
        {
            var matchPoints = match.PointsFor(squad.TeamId) ?? 0;
            cumulative += matchPoints;

            var lines = byMatch[match.Id].ToList();
            var rated = lines.Where(l => l.Rating is not null).ToList();
            var best = rated.OrderByDescending(l => l.Rating).FirstOrDefault();
            var opponent = MatchMapper.Ref(match.OpponentOf(squad.TeamId), teamMap);

            points.Add(new SquadTimelinePointDto(
                MatchMapper.ToDto(match, teamMap),
                match.IsHome(squad.TeamId),
                opponent.Name,
                opponent.ShortName,
                match.GoalsFor(squad.TeamId) ?? 0,
                match.GoalsAgainst(squad.TeamId) ?? 0,
                match.OutcomeFor(squad.TeamId),
                matchPoints,
                cumulative,
                lines.Count > 0,
                lines.Count(l => l.MinutesPlayed > 0),
                rated.Count > 0 ? Math.Round(rated.Average(l => l.Rating!.Value), 2) : null,
                best is null ? null : names.GetValueOrDefault(best.SquadPlayerId),
                best?.Rating));
        }

        return new SquadTimelineDto(summary, points);
    }
}
