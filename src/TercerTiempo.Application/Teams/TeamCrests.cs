using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Teams;

public static class TeamCrests
{
    // Los mapeadores de equipos son estáticos: la política se fija una vez al arrancar (Crests:ClubUploadsOnly).
    public static bool ClubUploadsOnly { get; set; }

    public static bool HasVisibleCrest(this Team team) => team.CrestKey is not null && (team.CrestFromClub || !ClubUploadsOnly);

    // Sube cuando cambia cómo se hacen las miniaturas (2: sin el fondo blanco pintado): así cambia la URL de todos los
    // escudos y el navegador no sigue enseñando la miniatura que ya tenía guardada (con ?v=, hasta un año).
    private const int ThumbnailRevision = 2;

    public static string Route(Guid teamId, string? crestKey = null)
    {
        var version = crestKey is null ? "" : ImageVersions.Query(crestKey);
        return $"/api/teams/{teamId}/crest{(version.Length == 0 ? "?" : $"{version}&")}r={ThumbnailRevision}";
    }

    public static string? CrestLink(this Team team) => team.HasVisibleCrest() ? Route(team.Id, team.CrestKey) : null;

    public static string PhotoRoute(Guid teamId, Guid entryId, string photoKey) =>
        $"/api/teams/{teamId}/roster/{entryId}/photo{ImageVersions.Query(photoKey)}";

    public static string? PhotoLink(this RosterEntry entry) => entry.PhotoKey is null ? null : PhotoRoute(entry.TeamId, entry.Id, entry.PhotoKey);
}
