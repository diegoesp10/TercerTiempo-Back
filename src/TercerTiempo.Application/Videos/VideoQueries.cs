using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Passes;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Videos;

public sealed record ListMatchVideosQuery(Guid MatchId) : IQuery<IReadOnlyList<MatchVideoDto>>;

internal sealed class ListMatchVideosHandler(
    ICurrentUser currentUser,
    IMatchStore matches,
    ISquadStore squads,
    IClubStore clubs,
    ITeamStore teams,
    ICoachStore coaches,
    IMatchVideoStore videos,
    IMatchPassStore passes,
    IMatchVideoViewStore views,
    TimeProvider clock) : IQueryHandler<ListMatchVideosQuery, IReadOnlyList<MatchVideoDto>>
{
    public async Task<IReadOnlyList<MatchVideoDto>> Handle(ListMatchVideosQuery query, CancellationToken cancellationToken)
    {
        _ = await matches.GetByIdAsync(query.MatchId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.MatchNotFound, query.MatchId);

        var list = await videos.GetByMatchAsync(query.MatchId, cancellationToken);
        if (list.Count == 0) return [];

        var squadMap = (await squads.GetByIdsAsync(list.Select(v => v.SquadId), cancellationToken)).ToDictionary(s => s.Id);

        var teamMap = (await teams.GetByIdsAsync(list.Select(v => v.TeamId), cancellationToken)).ToDictionary(t => t.Id);
        var coachMap = (await coaches.GetByIdsAsync(list.Where(v => v.UploadedByCoachId != null).Select(v => v.UploadedByCoachId!.Value), cancellationToken)).ToDictionary(c => c.Id);
        var clubMap = (await clubs.GetByIdsAsync(list.Where(v => v.UploadedByClubId != null).Select(v => v.UploadedByClubId!.Value), cancellationToken))
            .ToDictionary(c => c.Id);

        var insight = await PassAccess.AllAsync(currentUser, passes, cancellationToken);
        var club = currentUser.ClubId is { } clubId ? await clubs.GetByIdAsync(clubId, cancellationToken) : null;

        var visible = list
            .OrderBy(v => v.Part)
            .ThenBy(v => v.UploadedAt)
            .Select(v =>
            {
                var ownerSquad = squadMap.GetValueOrDefault(v.SquadId);
                var pass = insight.GetValueOrDefault((v.SquadId, v.MatchId), MatchInsight.None);
                var clubOwner = club?.Manages(v.TeamId) == true;
                var level = VideoAccess.LevelFor(v, ownerSquad, currentUser, pass, clock, clubOwner);
                // Descargan el club y el cuerpo técnico vigente; borrar, como todo lo que cambia la plantilla, solo el cuerpo
                // técnico: el club la consulta, pero no la lleva (el borrado le respondería 403).
                var staff = ownerSquad is not null && SquadAccess.IsStaff(ownerSquad, currentUser, clock);
                var manager = ownerSquad is not null && (staff || clubOwner);
                return (Video: v, Level: level, Pass: pass, ClubOwner: clubOwner, Manager: manager, Staff: staff);
            })
            .Where(x => x.Level != VideoAccessLevel.None)
            .ToList();

        // El contador solo para quien puede verlo; a quien solo puede pedirlo no se le dice ni cuánta gente lo ha visto.
        var watchable = visible.Where(x => VideoAccess.CanWatch(x.Level)).Select(x => x.Video.Id).ToList();
        var counts = watchable.Count == 0 ? new Dictionary<Guid, int>() : await views.CountByVideosAsync(watchable, cancellationToken);

        return visible
            .Select(x => VideoMapper.ToDto(x.Video,
                teamMap.GetValueOrDefault(x.Video.TeamId)?.Name ?? "Equipo",
                x.Video.UploadedByClubId is { } id ? clubMap.GetValueOrDefault(id)?.Name ?? "Club" : x.Video.UploadedByCoachId is { } coach ? coachMap.GetValueOrDefault(coach)?.DisplayName ?? "Cuerpo técnico" : "Equipo",
                x.Level, VideoAccess.CanDownload(x.Level, x.Manager, x.Pass), x.Staff, VideoMapper.UploadedBy(x.Video, currentUser.CoachId, currentUser.ClubId),
                counts.GetValueOrDefault(x.Video.Id), VideoViewers.CanSeeList(x.Video, currentUser, x.Level, x.ClubOwner)))
            .ToList();
    }
}

public sealed record MatchVideoProgressDto(
    [property: Description("El vídeo.")] Guid Id,
    [property: Description("Su estado: Uploaded (en cola), Processing (comprimiéndose), Ready o Failed.")] VideoStatus Status,
    [property: Description("Avance de la compresión en %, mientras está en Processing.")] int Progress);

// Lo que pregunta la página del partido mientras se comprime alguno de los vídeos que ya ve: su estado y su avance, en una
// consulta y sin volver a mirar permisos, pases ni nombres. Los ids salen de la lista, que ya aplicó los permisos, y de un
// vídeo que no conoce no se dice nada (ni que existe). El que ya no sale es que se ha borrado.
public sealed record GetMatchVideosProgressQuery(Guid MatchId, IReadOnlyList<Guid> VideoIds) : IQuery<IReadOnlyList<MatchVideoProgressDto>>;

internal sealed class GetMatchVideosProgressHandler(IMatchVideoStore videos) : IQueryHandler<GetMatchVideosProgressQuery, IReadOnlyList<MatchVideoProgressDto>>
{
    // Un partido tiene pocos vídeos (uno o dos por equipo); el tope solo evita una consulta con miles de ids.
    internal const int MaxVideos = 20;

    public async Task<IReadOnlyList<MatchVideoProgressDto>> Handle(GetMatchVideosProgressQuery query, CancellationToken cancellationToken)
    {
        var ids = query.VideoIds.Distinct().Take(MaxVideos).ToList();
        if (ids.Count == 0) return [];
        var rows = await videos.GetProgressAsync(query.MatchId, ids, cancellationToken);
        return rows.Select(r => new MatchVideoProgressDto(r.Id, r.Status, r.Progress)).ToList();
    }
}

public sealed record OpenVideoStreamQuery(Guid VideoId, string Ticket, bool Download = false) : IQuery<VideoStreamDto>;

internal sealed class OpenVideoStreamHandler(
    IVideoTickets tickets,
    IMatchVideoStore videos,
    IVideoStorage storage) : IQueryHandler<OpenVideoStreamQuery, VideoStreamDto>
{
    public async Task<VideoStreamDto> Handle(OpenVideoStreamQuery query, CancellationToken cancellationToken)
    {
        var grant = tickets.Resolve(query.Ticket)
            ?? throw new ForbiddenException(ErrorCode.VideoTicketInvalid);
        if (grant.VideoId != query.VideoId) throw new ForbiddenException(ErrorCode.VideoTicketInvalid);

        // El ticket de reproducción no sirve para descargar: la descarga tiene el suyo.
        if (query.Download && !grant.Download) throw new ForbiddenException(ErrorCode.VideoDownloadDenied);

        var video = await videos.GetByIdAsync(grant.VideoId, cancellationToken);
        if (video is null || video.IsDeleted)
            throw new NotFoundException(ErrorCode.VideoNotFound, grant.VideoId);

        // Con R2 el archivo no pasa por el servicio: el navegador lo pide a R2 con un enlace firmado (rangos incluidos).
        var link = await storage.DirectLinkAsync(video.StorageKey, new VideoLink(video.ContentType, query.Download ? video.FileName : null), cancellationToken);
        if (link is not null) return new VideoStreamDto(null, video.ContentType, video.FileName, video.SizeBytes, link);

        var content = await storage.OpenReadAsync(video.StorageKey, cancellationToken);
        return new VideoStreamDto(content, video.ContentType, video.FileName, video.SizeBytes);
    }
}
