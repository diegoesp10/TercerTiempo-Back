using Atilen.Application.Abstractions.Teams;
using Atilen.Application.Matches;
using Atilen.Application.Teams;

namespace Atilen.Repository.Teams;

public interface ITeamsRepository
{
    Task<IReadOnlyList<TeamSummaryDto>> ListAsync(Guid competitionId, CancellationToken cancellationToken = default);
    Task<TeamDetailDto> GetAsync(Guid teamId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchDto>> GetMatchesAsync(Guid teamId, CancellationToken cancellationToken = default);

    Task<CrestFile?> OpenCrestAsync(Guid teamId, int? size = null, CancellationToken cancellationToken = default);
    Task<CrestFile?> OpenRosterPhotoAsync(Guid teamId, Guid entryId, CancellationToken cancellationToken = default);
    Task<Application.Players.Card.PlayerCardDto> GetPlayerCardAsync(Guid teamId, Guid entryId, CancellationToken cancellationToken = default);
}
