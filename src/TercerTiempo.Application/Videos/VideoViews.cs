using System.ComponentModel;
using FluentValidation;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Passes;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos;

public sealed record VideoViewCountDto(
    Guid VideoId,
    [property: Description("Personas distintas que lo han visto, sin quien lo subió ni el club del equipo.")]
    int Views);

public sealed record VideoViewerDto(
    [property: Description("Nombre de la cuenta: el del jugador, el del técnico o el del club.")]
    string Name,
    [property: Description("Player, Coach o Club.")]
    AccountType Kind,
    [property: Description("La última vez lo vio con un pase del partido: no es de la plantilla.")]
    bool ViaPass,
    DateTimeOffset FirstViewedAt,
    DateTimeOffset LastViewedAt,
    [property: Description("Veces que lo ha visto; volver a verlo dentro de Videos:ViewRepeatMinutes minutos es la misma vez.")]
    int Times);

public sealed record VideoViewersDto(
    Guid VideoId,
    [property: Description("Personas distintas que lo han visto: las de la lista.")]
    int Views,
    [property: Description("De quien lo vio por última vez más recientemente a quien hace más.")]
    IReadOnlyList<VideoViewerDto> Viewers);

// Quién ve la lista de quién ha visto un vídeo y de quién no se apunta lo que ve (Diego, 01-12-2026): la cuenta que lo
// subió y el club del equipo, que da los pases y supervisa la plantilla; si el técnico deja el equipo, la sigue viendo el
// club. Los demás que pueden verlo (el resto del cuerpo técnico, los jugadores, quien tiene un pase y el administrador)
// solo ven cuántas personas distintas lo han visto.
internal static class VideoViewers
{
    public static bool IsOwner(MatchVideo video, ICurrentUser user, bool clubOwner) =>
        clubOwner || VideoMapper.UploadedBy(video, user.CoachId, user.ClubId);

    // Además tiene que seguir teniéndolo como propio: el técnico que dejó la plantilla ya no ve ni el vídeo ni la lista.
    public static bool CanSeeList(MatchVideo video, ICurrentUser user, VideoAccessLevel level, bool clubOwner) =>
        level == VideoAccessLevel.Owner && IsOwner(video, user, clubOwner);

    public static bool Counts(MatchVideo video, ICurrentUser user, VideoAccessLevel level, bool clubOwner) =>
        level is VideoAccessLevel.Owner or VideoAccessLevel.Pass && !user.IsAdmin && !IsOwner(video, user, clubOwner);

    public static VideoViewer? ViewerOf(ICurrentUser user) => user switch
    {
        { UserId: { } id, PlayerId: { } player } => new VideoViewer(id, player, null, null),
        { UserId: { } id, CoachId: { } coach } => new VideoViewer(id, null, coach, null),
        { UserId: { } id, ClubId: { } club } => new VideoViewer(id, null, null, club),
        _ => null,
    };

    // El mismo acceso que el del ticket de reproducción, mirado otra vez en el momento.
    public static async Task<(VideoAccessLevel Level, bool ClubOwner)> AccessAsync(
        MatchVideo video, ICurrentUser user, ISquadStore squads, IClubStore clubs, IMatchPassStore passes, TimeProvider clock, CancellationToken ct)
    {
        var squad = await squads.GetByIdAsync(video.SquadId, ct);
        var pass = await PassAccess.ForAsync(user, video.SquadId, video.MatchId, passes, ct);
        var clubOwner = squad is not null && await SquadAccess.IsClubOfAsync(squad, user, clubs, ct);
        return (VideoAccess.LevelFor(video, squad, user, pass, clock, clubOwner), clubOwner);
    }
}

// La web la manda tras unos segundos de reproducción, con el ticket con el que está reproduciendo.
public sealed record RecordVideoViewCommand(Guid VideoId, string Ticket) : ICommand<VideoViewCountDto>;

internal sealed class RecordVideoViewValidator : AbstractValidator<RecordVideoViewCommand>
{
    public RecordVideoViewValidator()
    {
        RuleFor(x => x.VideoId).NotEmpty();
        RuleFor(x => x.Ticket).NotEmpty().MaximumLength(100);
    }
}

internal sealed class RecordVideoViewHandler(
    ICurrentUser currentUser,
    IVideoTickets tickets,
    IMatchVideoStore videos,
    ISquadStore squads,
    IClubStore clubs,
    IMatchPassStore passes,
    IMatchVideoViewStore views,
    IUnitOfWork unitOfWork,
    IOptions<VideoOptions> options,
    TimeProvider clock) : ICommandHandler<RecordVideoViewCommand, VideoViewCountDto>
{
    public async Task<VideoViewCountDto> Handle(RecordVideoViewCommand command, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } userId)
            throw new UnauthenticatedException();

        // Solo vale el ticket de reproducción emitido a esta misma cuenta para este vídeo: el de otra persona, el de otro
        // vídeo o el de descarga no apuntan nada. Así una visualización solo llega de quien abrió de verdad el reproductor.
        var grant = tickets.Resolve(command.Ticket);
        if (grant is null || grant.VideoId != command.VideoId || grant.Download || grant.UserId != userId)
            throw new ForbiddenException(ErrorCode.VideoTicketInvalid);

        var settings = options.Value;
        var now = clock.GetUtcNow();
        if (now - grant.IssuedAt < TimeSpan.FromSeconds(Math.Max(0, settings.ViewMinSeconds)))
            throw new DomainException(ErrorCode.VideoViewTooSoon);

        var video = await videos.GetByIdAsync(command.VideoId, cancellationToken);
        if (video is null || video.IsDeleted)
            throw new NotFoundException(ErrorCode.VideoNotFound, command.VideoId);

        // Si desde el ticket le han revocado el pase o ha dejado la plantilla, ya no cuenta.
        var (level, clubOwner) = await VideoViewers.AccessAsync(video, currentUser, squads, clubs, passes, clock, cancellationToken);
        if (!VideoAccess.CanWatch(level))
            throw new ForbiddenException(ErrorCode.VideoNotAllowed);

        if (VideoViewers.Counts(video, currentUser, level, clubOwner) && VideoViewers.ViewerOf(currentUser) is { } viewer)
        {
            var viaPass = level == VideoAccessLevel.Pass;
            if (await views.GetAsync(video.Id, userId, cancellationToken) is { } seen)
                seen.Again(viaPass, now, TimeSpan.FromMinutes(Math.Max(0, settings.ViewRepeatMinutes)));
            else
                views.Add(MatchVideoView.First(video.Id, viewer, viaPass, now));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        var counts = await views.CountByVideosAsync([video.Id], cancellationToken);
        return new VideoViewCountDto(video.Id, counts.GetValueOrDefault(video.Id));
    }
}

public sealed record ListVideoViewersQuery(Guid VideoId) : IQuery<VideoViewersDto>;

internal sealed class ListVideoViewersHandler(
    ICurrentUser currentUser,
    IMatchVideoStore videos,
    ISquadStore squads,
    IClubStore clubs,
    IMatchPassStore passes,
    IMatchVideoViewStore views,
    IPlayerStore players,
    ICoachStore coaches,
    TimeProvider clock) : IQueryHandler<ListVideoViewersQuery, VideoViewersDto>
{
    public async Task<VideoViewersDto> Handle(ListVideoViewersQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated)
            throw new UnauthenticatedException();

        var video = await videos.GetByIdAsync(query.VideoId, cancellationToken);
        if (video is null || video.IsDeleted)
            throw new NotFoundException(ErrorCode.VideoNotFound, query.VideoId);

        var (level, clubOwner) = await VideoViewers.AccessAsync(video, currentUser, squads, clubs, passes, clock, cancellationToken);
        if (!VideoAccess.CanWatch(level))
            throw new ForbiddenException(level == VideoAccessLevel.Locked ? ErrorCode.VideoLocked : ErrorCode.VideoNotAllowed);
        if (!VideoViewers.CanSeeList(video, currentUser, level, clubOwner))
            throw new ForbiddenException(ErrorCode.VideoViewersOwnerOnly);

        var rows = await views.GetByVideoAsync(video.Id, cancellationToken);
        var playerIds = rows.Where(r => r.PlayerId != null).Select(r => r.PlayerId!.Value).Distinct().ToList();
        var coachIds = rows.Where(r => r.CoachId != null).Select(r => r.CoachId!.Value).Distinct().ToList();
        var clubIds = rows.Where(r => r.ClubId != null).Select(r => r.ClubId!.Value).Distinct().ToList();
        var playerNames = playerIds.Count == 0 ? new Dictionary<Guid, string>()
            : (await players.GetByIdsAsync(playerIds, cancellationToken)).ToDictionary(p => p.Id, p => p.DisplayName);
        var coachNames = coachIds.Count == 0 ? new Dictionary<Guid, string>()
            : (await coaches.GetByIdsAsync(coachIds, cancellationToken)).ToDictionary(c => c.Id, c => c.DisplayName);
        var clubNames = clubIds.Count == 0 ? new Dictionary<Guid, string>()
            : (await clubs.GetByIdsAsync(clubIds, cancellationToken)).ToDictionary(c => c.Id, c => c.Name);

        var viewers = rows
            .OrderByDescending(r => r.LastViewedAt)
            .Select(r => r switch
            {
                { PlayerId: { } id } => Row(r, playerNames.GetValueOrDefault(id) ?? "Jugador", AccountType.Player),
                { CoachId: { } id } => Row(r, coachNames.GetValueOrDefault(id) ?? "Técnico", AccountType.Coach),
                { ClubId: { } id } => Row(r, clubNames.GetValueOrDefault(id) ?? "Club", AccountType.Club),
                _ => Row(r, "Cuenta", AccountType.Player),
            })
            .ToList();
        return new VideoViewersDto(video.Id, viewers.Count, viewers);
    }

    private static VideoViewerDto Row(MatchVideoView view, string name, AccountType kind) =>
        new(name, kind, view.ViaPass, view.FirstViewedAt, view.LastViewedAt, view.Times);
}
