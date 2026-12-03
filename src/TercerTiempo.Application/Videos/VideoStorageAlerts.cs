using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Licensing;

namespace TercerTiempo.Application.Videos;

// Avisos del espacio de vídeo en la campanita del club, que es quien puede ampliarlo: al pasar del 80 % y del 95 % de lo
// que tiene, y cuando un vídeo no cabe. Del uso solo queda abierto el del nivel de ahora con el espacio de ahora: al
// subir de nivel, bajar (se borran vídeos, se comprime uno, caduca una subida) o cambiar el espacio, el anterior se da por
// resuelto. El de un vídeo que no cabe sigue hasta que cambia el espacio. El mismo aviso no vuelve en una semana, para que
// una subida que se empieza y se abandona cerca del límite no llene la campanita.
internal sealed class VideoStorageAlerts(IAlertStore alerts, ClubVideoSpace space, IClubStore clubs, ILicenseStore licenses, TimeProvider clock)
{
    public const string KeyPrefix = "video-storage:";
    public const string Link = "/club/espacio";

    // Del más alto al más bajo: el nivel es el primero que se alcanza.
    public static readonly IReadOnlyList<int> LevelsPercent = [95, 80];
    public static readonly TimeSpan Quiet = TimeSpan.FromDays(7);

    public async Task<VideoStorageAlertsSynced> SyncAsync(Club club, AccountLicense license, CancellationToken cancellationToken) =>
        await SyncAsync(club, await space.DescribeAsync(club, license, cancellationToken), null, cancellationToken);

    public Task<VideoStorageAlertsSynced> SyncAsync(Club club, ClubStorageDto summary, CancellationToken cancellationToken) =>
        SyncAsync(club, summary, null, cancellationToken);

    // Tras borrar un vídeo de un equipo: su club puede haber bajado de nivel. Sin club o sin licencia no hay espacio que
    // vigilar (y borrar no debe fallar por eso).
    public async Task<VideoStorageAlertsSynced> SyncTeamAsync(Guid teamId, CancellationToken cancellationToken)
    {
        if (await clubs.GetByTeamAsync(teamId, cancellationToken) is not { } club
            || await licenses.GetByClubAsync(club.Id, cancellationToken) is not { } license)
            return new VideoStorageAlertsSynced(0, 0);
        return await SyncAsync(club, license, cancellationToken);
    }

    // Un vídeo que no cabe: el club tiene que saberlo aunque el espacio no haya cambiado de nivel.
    public Task<VideoStorageAlertsSynced> RefusedAsync(Club club, ClubStorageDto summary, long sizeBytes, CancellationToken cancellationToken) =>
        SyncAsync(club, summary, sizeBytes, cancellationToken);

    public static int Level(long usedBytes, long limitBytes)
    {
        if (limitBytes <= 0) return usedBytes > 0 ? LevelsPercent[0] : 0;
        var percent = (decimal)usedBytes * 100 / limitBytes;
        return LevelsPercent.FirstOrDefault(level => percent >= level);
    }

    private async Task<VideoStorageAlertsSynced> SyncAsync(Club club, ClubStorageDto summary, long? refusedBytes, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var mine = (await alerts.GetForAsync(club.Id, null, null, cancellationToken)).Where(a => a.Kind == AlertKind.VideoStorageLow).ToList();
        var limitGb = summary.LimitBytes / StorageUnits.BytesPerGb;
        var level = Level(summary.UsedBytes, summary.LimitBytes);
        var usageKey = level > 0 ? $"{KeyPrefix}{level}:{limitGb}" : null;
        var refusedPrefix = $"{KeyPrefix}full:{limitGb}:";

        var resolved = 0;
        foreach (var alert in mine.Where(a => !a.IsResolved && a.Key != usageKey && !a.Key.StartsWith(refusedPrefix, StringComparison.Ordinal)))
        {
            alert.Resolve(now);
            resolved++;
        }

        var raised = 0;
        if (refusedBytes is { } size)
        {
            var key = $"{refusedPrefix}{DateOnly.FromDateTime(now.UtcDateTime):yyyy-MM-dd}";
            if (!mine.Any(a => a.Key == key))
            {
                alerts.Add(Alert.ForClub(club.Id, AlertKind.VideoStorageLow, key, "Un vídeo no ha cabido en el espacio del club",
                    $"Se ha intentado subir un vídeo de {StorageUnits.Text(size)} y a {club.Name} le quedan {StorageUnits.Text(summary.FreeBytes)} libres " +
                    $"de {StorageUnits.Text(summary.LimitBytes)}. Hasta que amplíes el espacio o se borren vídeos que ya no necesitéis, no se podrá subir.",
                    Link, null, now));
                raised++;
            }
        }

        // Con un vídeo que no ha cabido ya avisado, el del nivel sobra: su mensaje dice lo mismo.
        var refusedOpen = refusedBytes is not null || mine.Any(a => !a.IsResolved && a.Key.StartsWith(refusedPrefix, StringComparison.Ordinal));
        if (usageKey is not null && !refusedOpen && !mine.Any(a => a.Key == usageKey && (!a.IsResolved || now - a.CreatedAt < Quiet)))
        {
            var percent = (int)Math.Floor((decimal)summary.UsedBytes * 100 / Math.Max(1, summary.LimitBytes));
            alerts.Add(Alert.ForClub(club.Id, AlertKind.VideoStorageLow, usageKey,
                level >= LevelsPercent[0] ? "El espacio de vídeo está casi lleno" : "Queda poco espacio de vídeo",
                $"Los vídeos de {club.Name} ocupan {StorageUnits.Text(summary.UsedBytes)} de {StorageUnits.Text(summary.LimitBytes)} ({percent} %): " +
                $"quedan {StorageUnits.Text(summary.FreeBytes)} libres. Amplía el espacio o pide a los cuerpos técnicos que borren los vídeos que ya " +
                "no necesitéis, para poder seguir subiendo partidos.",
                Link, null, now));
            raised++;
        }

        return new VideoStorageAlertsSynced(raised, resolved);
    }
}

internal sealed record VideoStorageAlertsSynced(int Raised, int Resolved);
