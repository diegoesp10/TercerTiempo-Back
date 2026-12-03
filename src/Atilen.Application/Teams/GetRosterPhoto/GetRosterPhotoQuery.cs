using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Abstractions.Teams;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Teams.GetRosterPhoto;

public sealed record GetRosterPhotoQuery(Guid TeamId, Guid EntryId) : IQuery<CrestFile?>;

internal sealed class GetRosterPhotoHandler(
    ITeamStore teams,
    IPlayerPhotoStorage photos,
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    TimeProvider clock,
    PhotoAccessMemo memo) : IQueryHandler<GetRosterPhotoQuery, CrestFile?>
{
    public async Task<CrestFile?> Handle(GetRosterPhotoQuery query, CancellationToken cancellationToken)
    {
        var entry = await teams.GetRosterEntryAsync(query.EntryId, cancellationToken);
        if (entry is not { PhotoKey: { } key, Hidden: false } || entry.TeamId != query.TeamId) return null;
        if (!await PhotoAccess.CanSeeTeamPhotosAsync(entry.TeamId, entry.SeasonId, currentUser, squads, clubs, clock, memo, cancellationToken)) return null;
        return await photos.OpenReadAsync(key, cancellationToken);
    }
}
