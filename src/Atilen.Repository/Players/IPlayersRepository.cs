using Atilen.Application.Performances;
using Atilen.Application.Players;
using Atilen.Application.Players.JoinSquad;
using Atilen.Application.Squads;
using Atilen.Application.Squads.Suggestions;
using Atilen.Application.Stats;

namespace Atilen.Repository.Players;

public interface IPlayersRepository
{
    Task<SquadInviteDto> GetInviteAsync(string inviteCode, CancellationToken cancellationToken = default);
    Task<PlayerDto> JoinSquadAsync(JoinSquadAsPlayerCommand command, CancellationToken cancellationToken = default);
    Task<PlayerDto> LeaveSquadAsync(CancellationToken cancellationToken = default);
    Task<PlayerDashboardDto> GetDashboardAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PerformanceWithMatchDto>> GetMyPerformancesAsync(CancellationToken cancellationToken = default);
    Task<PlayerDto> UploadPhotoAsync(Application.Clubs.ManageTeams.CrestUpload file, CancellationToken cancellationToken = default);
    Task<PlayerDto> DeletePhotoAsync(CancellationToken cancellationToken = default);
    Task<PlayerDto> SetPublicProfileAsync(bool isPublic, CancellationToken cancellationToken = default);
    Task<Application.Abstractions.Teams.CrestFile?> OpenPhotoAsync(Guid playerId, CancellationToken cancellationToken = default);
    Task<SuggestionDto> SuggestAsync(SuggestPerformanceCommand command, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SuggestionDto>> ListMySuggestionsAsync(CancellationToken cancellationToken = default);
}
