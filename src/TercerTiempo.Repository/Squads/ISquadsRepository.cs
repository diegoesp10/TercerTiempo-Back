using TercerTiempo.Application.Clubs.ManageTeams;
using TercerTiempo.Application.OfficialSheets;
using TercerTiempo.Application.Squads;
using TercerTiempo.Application.Squads.Charts;
using TercerTiempo.Application.Squads.Injuries;
using TercerTiempo.Application.Squads.Suggestions;
using TercerTiempo.Application.Squads.TeamStats;

using TercerTiempo.Domain.Squads;

namespace TercerTiempo.Repository.Squads;

public interface ISquadsRepository
{
    Task<IReadOnlyList<SquadSummaryDto>> ListMineAsync(CancellationToken cancellationToken = default);
    Task<SquadDetailDto> GetAsync(Guid squadId, CancellationToken cancellationToken = default);

    Task<SquadPlayerDto> AddPlayerAsync(Guid squadId, SquadPlayerRequest request, CancellationToken cancellationToken = default);
    Task<SquadPlayerDto> UpdatePlayerAsync(Guid squadId, Guid squadPlayerId, SquadPlayerRequest request, CancellationToken cancellationToken = default);
    Task<SquadPlayerDto> RemovePlayerAsync(Guid squadId, Guid squadPlayerId, CancellationToken cancellationToken = default);
    Task<SquadPlayerDto> ReinstatePlayerAsync(Guid squadId, Guid squadPlayerId, CancellationToken cancellationToken = default);
    Task<SquadDetailDto> ImportRosterAsync(Guid squadId, CancellationToken cancellationToken = default);

    Task<SquadDetailDto> SetVisibilityAsync(Guid squadId, SquadVisibilityRequest request, CancellationToken cancellationToken = default);
    Task<SquadDetailDto> SetCallUpSizeAsync(Guid squadId, SquadCallUpSizeRequest request, CancellationToken cancellationToken = default);
    Task<SquadDetailDto> GeneratePlayerInviteCodeAsync(Guid squadId, Guid squadPlayerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SquadMatchDto>> ListMatchesAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<MatchSheetDto> GetMatchSheetAsync(Guid squadId, Guid matchId, CancellationToken cancellationToken = default);
    Task<MatchSheetDto> RecordMatchSheetAsync(Guid squadId, Guid matchId, MatchSheetRequest request, CancellationToken cancellationToken = default);
    Task<SheetComparisonDto> CompareMatchSheetAsync(Guid squadId, Guid matchId, bool refresh, CancellationToken cancellationToken = default);
    Task<SquadStatsDto> GetStatsAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<TeamMatchStatsDto> RecordTeamStatsAsync(Guid squadId, Guid matchId, TeamMatchStatsInput request, CancellationToken cancellationToken = default);
    Task<SquadTeamStatsDto> GetTeamStatsAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<Application.Squads.Stats.SquadSeasonTableDto> GetSeasonTableAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<Application.Squads.Suspensions.SquadDisciplineDto> GetDisciplineAsync(Guid squadId, CancellationToken cancellationToken = default);

    Task<SquadPlayerProfileDto> GetPlayerProfileAsync(Guid squadId, Guid squadPlayerId, CancellationToken cancellationToken = default);
    Task<Application.Stats.League.LeagueComparisonDto> GetLeagueComparisonAsync(Guid squadId, Guid squadPlayerId, Domain.Players.Position? comparedAs, CancellationToken cancellationToken = default);
    Task<SquadTimelineDto> GetTimelineAsync(Guid squadId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InjuryTypeDto>> ListInjuryTypesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BodySiteDto>> ListBodySitesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> ListInjuriesAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> RecordInjuryAsync(Guid squadId, InjuryRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> UpdateInjuryAsync(Guid squadId, Guid injuryId, InjuryRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> CloseInjuryAsync(Guid squadId, Guid injuryId, CloseInjuryRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> ReopenInjuryAsync(Guid squadId, Guid injuryId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> RecordRelapseAsync(Guid squadId, Guid injuryId, RelapseRequest request, CancellationToken cancellationToken = default);
    Task<PlayerInjuryHistoryDto> GetPlayerInjuryHistoryAsync(Guid squadId, Guid squadPlayerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> DeleteInjuryAsync(Guid squadId, Guid injuryId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryProposalDto>> ListInjuryProposalsAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryProposalDto>> DismissInjuryProposalAsync(Guid squadId, Guid proposalId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchInjuryDto>> ListMatchInjuriesAsync(Guid squadId, Guid matchId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryOccasionDto>> ListInjuryOccasionsAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> UploadInjuryDocumentAsync(Guid squadId, Guid injuryId, InjuryDocumentKind kind, string? note, CrestUpload file, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InjuryDto>> DeleteInjuryDocumentAsync(Guid squadId, Guid injuryId, Guid documentId, CancellationToken cancellationToken = default);
    Task<InjuryDocumentFile> OpenInjuryDocumentAsync(Guid squadId, Guid injuryId, Guid documentId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SuggestionDto>> ListSuggestionsAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SuggestionDto>> ResolveSuggestionAsync(Guid squadId, Guid suggestionId, ResolveSuggestionRequest request, CancellationToken cancellationToken = default);
}
