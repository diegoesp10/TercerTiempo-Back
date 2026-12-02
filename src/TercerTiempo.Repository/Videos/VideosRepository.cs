using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Videos;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Repository.Videos;

// Lo que atiende el servicio de vídeo: subida (de una vez o por trozos), tickets, reproducción, descarga, visualizaciones,
// borrado y el espacio de vídeo de cada club.
public interface IVideosRepository
{
    Task<VideoTicketDto> IssueTicketAsync(Guid videoId, bool download, CancellationToken cancellationToken = default);
    Task<VideoStreamDto> OpenStreamAsync(Guid videoId, string ticket, bool download, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid videoId, CancellationToken cancellationToken = default);
    Task<VideoViewCountDto> RecordViewAsync(Guid videoId, RecordVideoViewRequest request, CancellationToken cancellationToken = default);
    Task<VideoViewersDto> GetViewersAsync(Guid videoId, CancellationToken cancellationToken = default);

    Task<MatchVideoDto> UploadAsync(Guid squadId, Guid matchId, VideoPart part, VideoUpload file, CancellationToken cancellationToken = default);
    Task<VideoUploadDto> BeginUploadAsync(Guid squadId, Guid matchId, BeginVideoUploadRequest request, CancellationToken cancellationToken = default);
    Task<VideoUploadDto> GetUploadAsync(Guid squadId, Guid uploadId, CancellationToken cancellationToken = default);
    Task<VideoUploadDto> AppendChunkAsync(Guid squadId, Guid uploadId, int chunkIndex, long length, Stream content, CancellationToken cancellationToken = default);
    Task<MatchVideoDto> CompleteUploadAsync(Guid squadId, Guid uploadId, CancellationToken cancellationToken = default);
    Task<bool> CancelUploadAsync(Guid squadId, Guid uploadId, CancellationToken cancellationToken = default);

    Task<ClubStorageDto> GetSquadSpaceAsync(Guid squadId, CancellationToken cancellationToken = default);
    Task<ClubStorageReportDto> GetClubStorageAsync(CancellationToken cancellationToken = default);
    Task<ClubStorageCheckDto> CheckClubStorageAsync(CancellationToken cancellationToken = default);
}

internal sealed class VideosRepository(
    ICommandHandler<IssueVideoTicketCommand, VideoTicketDto> issueTicket,
    IQueryHandler<OpenVideoStreamQuery, VideoStreamDto> openStream,
    ICommandHandler<DeleteVideoCommand, bool> delete,
    ICommandHandler<RecordVideoViewCommand, VideoViewCountDto> recordView,
    IQueryHandler<ListVideoViewersQuery, VideoViewersDto> listViewers,
    ICommandHandler<UploadMatchVideoCommand, MatchVideoDto> upload,
    ICommandHandler<BeginVideoUploadCommand, VideoUploadDto> beginUpload,
    IQueryHandler<GetVideoUploadQuery, VideoUploadDto> getUpload,
    ICommandHandler<AppendVideoChunkCommand, VideoUploadDto> appendChunk,
    ICommandHandler<CompleteVideoUploadCommand, MatchVideoDto> completeUpload,
    ICommandHandler<CancelVideoUploadCommand, bool> cancelUpload,
    IQueryHandler<GetSquadVideoSpaceQuery, ClubStorageDto> squadSpace,
    IQueryHandler<GetClubStorageQuery, ClubStorageReportDto> clubStorage,
    ICommandHandler<CheckClubStorageCommand, ClubStorageCheckDto> checkClubStorage) : IVideosRepository
{
    public Task<VideoTicketDto> IssueTicketAsync(Guid videoId, bool download, CancellationToken cancellationToken = default) =>
        issueTicket.Handle(new IssueVideoTicketCommand(videoId, download), cancellationToken);

    public Task<VideoStreamDto> OpenStreamAsync(Guid videoId, string ticket, bool download, CancellationToken cancellationToken = default) =>
        openStream.Handle(new OpenVideoStreamQuery(videoId, ticket, download), cancellationToken);

    public Task<bool> DeleteAsync(Guid videoId, CancellationToken cancellationToken = default) =>
        delete.Handle(new DeleteVideoCommand(videoId), cancellationToken);

    public Task<VideoViewCountDto> RecordViewAsync(Guid videoId, RecordVideoViewRequest request, CancellationToken cancellationToken = default) =>
        recordView.Handle(request.ToCommand(videoId), cancellationToken);

    public Task<VideoViewersDto> GetViewersAsync(Guid videoId, CancellationToken cancellationToken = default) =>
        listViewers.Handle(new ListVideoViewersQuery(videoId), cancellationToken);

    public Task<MatchVideoDto> UploadAsync(Guid squadId, Guid matchId, VideoPart part, VideoUpload file, CancellationToken cancellationToken = default) =>
        upload.Handle(new UploadMatchVideoCommand(squadId, matchId, part, file), cancellationToken);

    public Task<VideoUploadDto> BeginUploadAsync(Guid squadId, Guid matchId, BeginVideoUploadRequest request, CancellationToken cancellationToken = default) =>
        beginUpload.Handle(request.ToCommand(squadId, matchId), cancellationToken);

    public Task<VideoUploadDto> GetUploadAsync(Guid squadId, Guid uploadId, CancellationToken cancellationToken = default) =>
        getUpload.Handle(new GetVideoUploadQuery(squadId, uploadId), cancellationToken);

    public Task<VideoUploadDto> AppendChunkAsync(Guid squadId, Guid uploadId, int chunkIndex, long length, Stream content, CancellationToken cancellationToken = default) =>
        appendChunk.Handle(new AppendVideoChunkCommand(squadId, uploadId, chunkIndex, length, content), cancellationToken);

    public Task<MatchVideoDto> CompleteUploadAsync(Guid squadId, Guid uploadId, CancellationToken cancellationToken = default) =>
        completeUpload.Handle(new CompleteVideoUploadCommand(squadId, uploadId), cancellationToken);

    public Task<bool> CancelUploadAsync(Guid squadId, Guid uploadId, CancellationToken cancellationToken = default) =>
        cancelUpload.Handle(new CancelVideoUploadCommand(squadId, uploadId), cancellationToken);

    public Task<ClubStorageDto> GetSquadSpaceAsync(Guid squadId, CancellationToken cancellationToken = default) =>
        squadSpace.Handle(new GetSquadVideoSpaceQuery(squadId), cancellationToken);

    public Task<ClubStorageReportDto> GetClubStorageAsync(CancellationToken cancellationToken = default) =>
        clubStorage.Handle(new GetClubStorageQuery(), cancellationToken);

    public Task<ClubStorageCheckDto> CheckClubStorageAsync(CancellationToken cancellationToken = default) =>
        checkClubStorage.Handle(new CheckClubStorageCommand(), cancellationToken);
}
