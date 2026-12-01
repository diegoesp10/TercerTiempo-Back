using TercerTiempo.Domain.Common;

namespace TercerTiempo.Domain.Videos;

// La cuenta que ve un vídeo: su usuario y su perfil (jugador, técnico o club), que es de donde sale el nombre en la lista.
public readonly record struct VideoViewer(Guid UserId, Guid? PlayerId, Guid? CoachId, Guid? ClubId);

// Quién ha visto un vídeo: una fila por persona y vídeo, con la primera y la última vez y cuántas veces. La web la manda
// tras unos segundos de reproducción, no al abrir la página. Volver a verlo dentro del mismo rato (Videos:ViewRepeatMinutes)
// es la misma vez. Lo que ven quien lo subió y el club del equipo no se apunta, ni lo del administrador.
public sealed class MatchVideoView : AggregateRoot
{
    public Guid VideoId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? PlayerId { get; private set; }
    public Guid? CoachId { get; private set; }
    public Guid? ClubId { get; private set; }

    // La última vez lo vio con un pase del partido (no es de la plantilla).
    public bool ViaPass { get; private set; }
    public DateTimeOffset FirstViewedAt { get; private set; }
    public DateTimeOffset LastViewedAt { get; private set; }
    public int Times { get; private set; }

    private MatchVideoView() { }

    public static MatchVideoView First(Guid videoId, VideoViewer viewer, bool viaPass, DateTimeOffset now)
    {
        var profiles = (viewer.PlayerId is null ? 0 : 1) + (viewer.CoachId is null ? 0 : 1) + (viewer.ClubId is null ? 0 : 1);
        if (profiles != 1)
            throw new ArgumentException("Una visualización es de una cuenta de jugador, de técnico o de club.", nameof(viewer));

        return new MatchVideoView
        {
            Id = NewId(),
            VideoId = Guard.NotEmpty(videoId, nameof(videoId)),
            UserId = Guard.NotEmpty(viewer.UserId, nameof(viewer.UserId)),
            PlayerId = viewer.PlayerId,
            CoachId = viewer.CoachId,
            ClubId = viewer.ClubId,
            ViaPass = viaPass,
            FirstViewedAt = now,
            LastViewedAt = now,
            Times = 1,
        };
    }

    // Devuelve si cuenta como una vez más: no si lo vio por última vez hace menos de sameViewing (seguir viéndolo tras
    // recargar la página o volver al rato es la misma vez).
    public bool Again(bool viaPass, DateTimeOffset now, TimeSpan sameViewing)
    {
        var counts = now - LastViewedAt >= sameViewing;
        if (counts) Times++;
        if (now > LastViewedAt) LastViewedAt = now;
        ViaPass = viaPass;
        return counts;
    }
}

public interface IMatchVideoViewStore
{
    Task<MatchVideoView?> GetAsync(Guid videoId, Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchVideoView>> GetByVideoAsync(Guid videoId, CancellationToken cancellationToken = default);

    // Cuántas personas distintas han visto cada vídeo; los que nadie ha visto no salen.
    Task<IReadOnlyDictionary<Guid, int>> CountByVideosAsync(IReadOnlyCollection<Guid> videoIds, CancellationToken cancellationToken = default);
    void Add(MatchVideoView view);
    void Remove(MatchVideoView view);
}
