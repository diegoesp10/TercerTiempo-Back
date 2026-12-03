using Atilen.Application.Matches;
using Atilen.Application.Matches.GetMatchPreview;
using Atilen.Application.OfficialSheets;
using Atilen.Application.Videos;

namespace Atilen.Repository.Matches;

public interface IMatchesRepository
{
    Task<MatchDetailDto> GetAsync(Guid matchId, CancellationToken cancellationToken = default);
    Task<MatchPreviewDto> GetPreviewAsync(Guid matchId, CancellationToken cancellationToken = default);
    Task<OfficialSheetDto> GetOfficialSheetAsync(Guid matchId, bool refresh, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchVideoDto>> ListVideosAsync(Guid matchId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchVideoProgressDto>> GetVideosProgressAsync(Guid matchId, IReadOnlyList<Guid> videoIds, CancellationToken cancellationToken = default);
}
