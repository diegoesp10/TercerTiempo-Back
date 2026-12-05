using Atilen.Application.Competitions;
using Atilen.Application.Competitions.Matchdays;
using Atilen.Application.Seasons;

namespace Atilen.Repository.Competitions;

public interface ICompetitionsRepository
{
    Task<IReadOnlyList<CompetitionDto>> ListAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SeasonYearDto>> ListSeasonsAsync(CancellationToken cancellationToken = default);

    Task<CompetitionMatchdayDto> GetMatchdayAsync(Guid competitionId, int? matchday, CancellationToken cancellationToken = default);
}
