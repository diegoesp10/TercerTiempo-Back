using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Abstractions.Teams;
using Atilen.Application.Matches;
using Atilen.Application.Matches.ListTeamMatches;
using Atilen.Application.Teams;
using Atilen.Application.Teams.GetTeam;
using Atilen.Application.Teams.GetRosterPhoto;
using Atilen.Application.Teams.GetTeamCrest;
using Atilen.Application.Teams.ListTeams;

namespace Atilen.Repository.Teams;

internal sealed class TeamsRepository(
    IQueryHandler<ListTeamsQuery, IReadOnlyList<TeamSummaryDto>> listTeams,
    IQueryHandler<GetTeamQuery, TeamDetailDto> getTeam,
    IQueryHandler<ListTeamMatchesQuery, IReadOnlyList<MatchDto>> listMatches,
    IQueryHandler<GetTeamCrestQuery, CrestFile?> getCrest,
    IQueryHandler<GetRosterPhotoQuery, CrestFile?> getRosterPhoto,
    IQueryHandler<Application.Players.Card.GetPlayerCardQuery, Application.Players.Card.PlayerCardDto> getPlayerCard) : ITeamsRepository
{
    public Task<IReadOnlyList<TeamSummaryDto>> ListAsync(Guid competitionId, CancellationToken cancellationToken = default) =>
        listTeams.Handle(new ListTeamsQuery(competitionId), cancellationToken);

    public Task<TeamDetailDto> GetAsync(Guid teamId, CancellationToken cancellationToken = default) =>
        getTeam.Handle(new GetTeamQuery(teamId), cancellationToken);

    public Task<IReadOnlyList<MatchDto>> GetMatchesAsync(Guid teamId, CancellationToken cancellationToken = default) =>
        listMatches.Handle(new ListTeamMatchesQuery(teamId), cancellationToken);

    public Task<CrestFile?> OpenCrestAsync(Guid teamId, int? size = null, CancellationToken cancellationToken = default) =>
        getCrest.Handle(new GetTeamCrestQuery(teamId, size), cancellationToken);

    public Task<CrestFile?> OpenRosterPhotoAsync(Guid teamId, Guid entryId, CancellationToken cancellationToken = default) =>
        getRosterPhoto.Handle(new GetRosterPhotoQuery(teamId, entryId), cancellationToken);

    public Task<Application.Players.Card.PlayerCardDto> GetPlayerCardAsync(Guid teamId, Guid entryId, CancellationToken cancellationToken = default) =>
        getPlayerCard.Handle(new Application.Players.Card.GetPlayerCardQuery(teamId, entryId), cancellationToken);
}
