using Atilen.Application.Stats;
using Atilen.Application.Stats.Predictions;

namespace Atilen.Repository.Stats;

public interface IStatsRepository
{
    Task<LeagueTableDto> GetLeagueTableAsync(Guid? competitionId, CancellationToken cancellationToken = default);
    Task<LeaguePredictionDto> GetPredictionAsync(Guid competitionId, int? matchday, CancellationToken cancellationToken = default);
    Task<LeaguePredictionEvolutionDto> GetPredictionEvolutionAsync(Guid competitionId, CancellationToken cancellationToken = default);
}
