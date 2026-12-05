using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Competitions;
using Atilen.Application.Competitions.ListCompetitions;
using Atilen.Application.Competitions.Matchdays;
using Atilen.Application.Seasons;

namespace Atilen.Repository.Competitions;

internal sealed class CompetitionsRepository(
    IQueryHandler<ListCompetitionsQuery, IReadOnlyList<CompetitionDto>> listCompetitions,
    IQueryHandler<GetCompetitionMatchdayQuery, CompetitionMatchdayDto> getMatchday,
    IQueryHandler<ListSeasonsQuery, IReadOnlyList<SeasonYearDto>> listSeasons) : ICompetitionsRepository
{
    public Task<IReadOnlyList<SeasonYearDto>> ListSeasonsAsync(CancellationToken cancellationToken = default) =>
        listSeasons.Handle(new ListSeasonsQuery(), cancellationToken);

    public Task<IReadOnlyList<CompetitionDto>> ListAsync(CancellationToken cancellationToken = default) =>
        listCompetitions.Handle(new ListCompetitionsQuery(), cancellationToken);

    public Task<CompetitionMatchdayDto> GetMatchdayAsync(Guid competitionId, int? matchday, CancellationToken cancellationToken = default) =>
        getMatchday.Handle(new GetCompetitionMatchdayQuery(competitionId, matchday), cancellationToken);
}
