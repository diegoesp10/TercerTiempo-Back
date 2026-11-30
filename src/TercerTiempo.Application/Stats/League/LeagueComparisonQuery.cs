using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Squads;
using TercerTiempo.Application.Teams;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Stats.League;

public sealed record LeagueMetricDto(
    string Key,
    string Label,
    [property: Description("per90 (por cada 90 minutos), percent, rating o minutes.")]
    string Unit,
    [property: Description("true si cuanto menos, mejor (goles encajados).")]
    bool LowerIsBetter,
    [property: Description("El del jugador; null si no tiene datos para esta cifra.")]
    double? Value,
    [property: Description("Media de los jugadores del puesto en la liga (90' o más).")]
    double? Average,
    [property: Description("El mejor de los jugadores del puesto en la liga.")]
    double? Best,
    [property: Description("Percentil del jugador entre los del puesto: P75 = mejor que el 75 %.")]
    double? Percentile,
    [property: Description("Su puesto entre los Ranked jugadores del puesto con dato (1 = el mejor).")]
    int? Rank,
    int Ranked);

public sealed record LeagueMetricValueDto(string Key, double? Value, double? Percentile);

public sealed record LeaguePeerDto(
    Guid SquadPlayerId,
    string Name,
    Guid TeamId,
    string TeamName,
    string TeamShortName,
    string? TeamCrestUrl,
    [property: Description("De la misma plantilla que el jugador comparado.")]
    bool SameSquad,
    int Matches,
    int Minutes,
    IReadOnlyList<LeagueMetricValueDto> Values);

public sealed record LeagueComparisonDto(
    SquadSummaryDto Squad,
    Guid SquadPlayerId,
    string PlayerName,
    [property: Description("La posición de su ficha.")]
    Position? Position,
    [property: Description("El puesto con el que se compara (el suyo o el elegido); null: todos los puestos.")]
    Position? ComparedAs,
    int Matches,
    int Minutes,
    [property: Description("Minutos con los que un jugador entra en la comparación (los números por 90' con menos no dicen nada).")]
    int MinMinutes,
    [property: Description("Jugadores del puesto con los que se compara, de su plantilla y de las plantillas de la liga abiertas a solicitudes.")]
    int PlayersCompared,
    int SquadsCompared,
    IReadOnlyList<LeagueMetricDto> Metrics,
    [property: Description("Con quién se puede comparar uno a uno: sus compañeros del puesto y, de las plantillas abiertas a solicitudes, los jugadores del puesto que han hecho público su perfil.")]
    IReadOnlyList<LeaguePeerDto> Peers);

public sealed record GetLeagueComparisonQuery(Guid SquadId, Guid SquadPlayerId, Position? As = null) : IQuery<LeagueComparisonDto>;

// Cómo juega un jugador frente a los de su puesto en toda la liga. Las medias, los percentiles y los puestos salen de su
// plantilla y de las abiertas a solicitudes, como la media de la liga del panel del jugador; de esas otras plantillas
// solo se nombra a quien ha hecho público su perfil (el resto cuenta, pero nunca aparece uno a uno).
internal sealed class GetLeagueComparisonHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IPerformanceStore performances,
    IPlayerStore players,
    ITeamStore teams,
    ICompetitionStore competitions,
    IClubStore clubs,
    TimeProvider clock) : IQueryHandler<GetLeagueComparisonQuery, LeagueComparisonDto>
{
    public async Task<LeagueComparisonDto> Handle(GetLeagueComparisonQuery query, CancellationToken cancellationToken)
    {
        var squad = await squads.GetByIdAsync(query.SquadId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.SquadNotFound, query.SquadId);
        await SquadAccess.EnsureCanViewAsync(squad, currentUser, clock, clubs, cancellationToken);

        var entry = squad.Players.FirstOrDefault(p => p.Id == query.SquadPlayerId)
            ?? throw new NotFoundException(ErrorCode.SquadPlayerNotFound, query.SquadPlayerId);
        var comparedAs = query.As ?? entry.Position;
        var metrics = LeagueMetrics.For(comparedAs);

        var totals = await performances.GetComparableDetailTotalsBySeasonAsync(squad.SeasonId, squad.Id, cancellationToken);
        var squadIds = totals.Select(t => t.SquadId).Append(squad.Id).Distinct().ToList();
        var comparable = (await squads.GetByIdsAsync(squadIds, cancellationToken)).ToDictionary(s => s.Id);
        comparable[squad.Id] = squad;

        var positions = comparable.Values.SelectMany(s => s.Players).ToDictionary(p => p.Id);
        var mine = totals.FirstOrDefault(t => t.SquadPlayerId == entry.Id) ?? Empty(entry.Id, squad.Id);

        // Los del puesto con minutos suficientes (todos los puestos si no se compara con uno).
        var population = totals
            .Where(t => t.Minutes >= LeagueMetrics.MinMinutes
                && positions.TryGetValue(t.SquadPlayerId, out var player)
                && (comparedAs is null || player.Position == comparedAs))
            .ToList();

        // Con quien compararse uno a uno: los compañeros del puesto y, de las otras plantillas (abiertas a solicitudes),
        // los que han hecho público su perfil. Los que se han ido del equipo cuentan en la media, pero no se eligen.
        var linked = population
            .Where(t => t.SquadId != squad.Id)
            .Select(t => positions[t.SquadPlayerId].PlayerId)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var publicProfiles = (await players.GetByIdsAsync(linked, cancellationToken))
            .Where(p => p.PublicProfile)
            .Select(p => p.Id)
            .ToHashSet();
        var peers = population
            .Where(t => t.SquadPlayerId != entry.Id)
            .Where(t => positions[t.SquadPlayerId].IsActive)
            .Where(t => t.SquadId == squad.Id
                || (comparable[t.SquadId].Visibility == SquadVisibility.Public
                    && positions[t.SquadPlayerId].PlayerId is { } playerId && publicProfiles.Contains(playerId)))
            .ToList();

        var teamMap = (await teams.GetByIdsAsync(comparable.Values.Select(s => s.TeamId).Distinct(), cancellationToken)).ToDictionary(t => t.Id);

        var columns = metrics.Select(m => (Metric: m, Values: population.Select(m.Value).OfType<double>().ToList())).ToList();

        var metricDtos = columns.Select(c =>
        {
            var value = c.Metric.Value(mine);
            // El jugador cuenta en su percentil y su puesto aunque no llegue a los minutos o se compare con otro puesto.
            var ranked = population.Any(t => t.SquadPlayerId == entry.Id) || value is null ? c.Values : [.. c.Values, value.Value];
            return new LeagueMetricDto(
                c.Metric.Key,
                c.Metric.Label,
                c.Metric.Unit,
                c.Metric.LowerIsBetter,
                value,
                c.Values.Count > 0 ? Math.Round(c.Values.Average(), 2) : null,
                c.Values.Count > 0 ? (c.Metric.LowerIsBetter ? c.Values.Min() : c.Values.Max()) : null,
                LeagueMetrics.Percentile(value, ranked, c.Metric.LowerIsBetter),
                LeagueMetrics.Rank(value, ranked, c.Metric.LowerIsBetter),
                ranked.Count);
        }).ToList();

        var peerDtos = peers
            .Select(t =>
            {
                var player = positions[t.SquadPlayerId];
                var team = teamMap.GetValueOrDefault(comparable[t.SquadId].TeamId);
                return new LeaguePeerDto(
                    t.SquadPlayerId,
                    player.FullName,
                    comparable[t.SquadId].TeamId,
                    team?.Name ?? string.Empty,
                    team?.ShortName ?? string.Empty,
                    team?.CrestLink(),
                    t.SquadId == squad.Id,
                    t.Matches,
                    t.Minutes,
                    columns.Select(c =>
                    {
                        var value = c.Metric.Value(t);
                        return new LeagueMetricValueDto(c.Metric.Key, value, LeagueMetrics.Percentile(value, c.Values, c.Metric.LowerIsBetter));
                    }).ToList());
            })
            .OrderByDescending(p => p.SameSquad)
            .ThenBy(p => p.TeamName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new LeagueComparisonDto(
            await SquadMapper.ToSummaryAsync(squad, currentUser.CoachId, clock, teams, competitions, cancellationToken),
            entry.Id,
            entry.FullName,
            entry.Position,
            comparedAs,
            mine.Matches,
            mine.Minutes,
            LeagueMetrics.MinMinutes,
            population.Count,
            population.Select(t => t.SquadId).Distinct().Count(),
            metricDtos,
            peerDtos);
    }

    private static PlayerSeasonDetailTotals Empty(Guid squadPlayerId, Guid squadId) =>
        new(squadPlayerId, squadId, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null);
}
