using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Matches;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Competitions.Matchdays;

public sealed record GetCompetitionMatchdayQuery(Guid CompetitionId, int? Matchday) : IQuery<CompetitionMatchdayDto>;

public sealed record CompetitionMatchdayDto(
    Guid CompetitionId,
    string CompetitionName,
    [property: System.ComponentModel.Description("null si la competición aún no tiene temporada en curso.")]
    SeasonDto? Season,
    int? Matchday,
    int? CurrentMatchday,
    IReadOnlyList<MatchdaySummaryDto> Matchdays,
    IReadOnlyList<MatchDto> Matches,
    [property: System.ComponentModel.Description("Explicación cuando no hay partidos (temporada nueva o sin calendario).")]
    string? Notice);

public sealed record MatchdaySummaryDto(
    int Number,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    DateTimeOffset ReferenceAt,
    int Matches,
    int Played);

internal sealed class GetCompetitionMatchdayHandler(
    ICompetitionStore competitions,
    IMatchStore matches,
    ITeamStore teams,
    Seasons.ISeasonContext seasons,
    PublicDataCache cache,
    IOfficialSheetStore sheets,
    TimeProvider clock) : IQueryHandler<GetCompetitionMatchdayQuery, CompetitionMatchdayDto>
{
    // Los partidos de la temporada y sus equipos, de solo lectura: la jornada en curso se calcula en cada petición.
    private sealed record SeasonMatches(IReadOnlyList<Match> All, IReadOnlyDictionary<Guid, Team> Teams);

    public async Task<CompetitionMatchdayDto> Handle(GetCompetitionMatchdayQuery query, CancellationToken cancellationToken)
    {
        var competition = await competitions.GetByIdAsync(query.CompetitionId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.CompetitionNotFound, query.CompetitionId);

        // Temporada nueva o aún sin calendario: no es un error, solo no hay datos todavía.
        if (Common.Resolvers.SeasonFor(competition, await seasons.SelectedAsync(cancellationToken)) is not { } season)
            return new CompetitionMatchdayDto(competition.Id, competition.Name, null, null, null, [], [], "Todavía no hay temporada en curso: los partidos aparecerán cuando la federación publique el calendario.");

        var seasonMatches = await cache.GetAsync($"matchday:{season.Id}", [PublicTags.Structure, PublicTags.Matches(season.Id)], async ct =>
        {
            var list = await matches.GetBySeasonAsync(season.Id, ct);
            var teamIds = list.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct();
            return new SeasonMatches(list, (await teams.GetByIdsAsync(teamIds, ct)).ToDictionary(t => t.Id));
        }, cancellationToken);
        var all = seasonMatches.All;
        if (all.Count == 0)
            return new CompetitionMatchdayDto(competition.Id, competition.Name, SeasonDto.From(competition, season), null, null, [], [], "Todavía no hay partidos de esta temporada: aparecerán cuando la federación publique el calendario.");

        var summaries = MatchdayCalculator.Summaries(all);
        var current = MatchdayCalculator.Current(all, clock.GetUtcNow());

        var matchday = query.Matchday ?? current;
        if (query.Matchday is { } requested && summaries.All(s => s.Number != requested))
            throw new NotFoundException(ErrorCode.MatchdayNotFound, requested);

        var selected = all
            .Where(m => m.Matchday == matchday)
            .OrderBy(m => m.KickoffAt)
            .ThenBy(m => m.Id)
            .ToList();

        var teamMap = seasonMatches.Teams;
        // Fuera de la caché: un acta pasa de sin cerrar a cerrada sin que cambien los partidos.
        var provisional = await sheets.GetProvisionalMatchIdsAsync(selected.Select(m => m.Id), cancellationToken);

        return new CompetitionMatchdayDto(
            competition.Id,
            competition.Name,
            SeasonDto.From(competition, season),
            matchday,
            current,
            summaries,
            selected.Select(m => MatchMapper.ToDto(m, teamMap, provisional)).ToList(),
            null);
    }
}
