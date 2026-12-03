using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Common;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Videos;

namespace Atilen.Application.Videos;

internal static class VideoManagers
{
    public static async Task<(Guid? CoachId, Guid? ClubId, string Name)> CurrentAsync(
        ICurrentUser user, ICoachStore coaches, IClubStore clubs, CancellationToken ct)
    {
        if (user.ClubId != null)
        {
            var club = await Resolvers.CurrentClubAsync(user, clubs, ct);
            return (null, club.Id, club.Name);
        }
        var coach = await Resolvers.CurrentCoachAsync(user, coaches, ct);
        return (coach.Id, null, coach.DisplayName);
    }

    public static async Task<string> UploaderNameAsync(MatchVideo video, ICoachStore coaches, IClubStore clubs, CancellationToken ct) =>
        video.UploadedByClubId is { } clubId
            ? (await clubs.GetByIdAsync(clubId, ct))?.Name ?? "Club"
            : video.UploadedByCoachId is { } coachId
                ? (await coaches.GetByIdAsync(coachId, ct))?.DisplayName ?? "Cuerpo técnico"
                : "Equipo";
}
