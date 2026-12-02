using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Videos;

namespace TercerTiempo.Repository.Videos;

public sealed record DeleteOrphanVideoFilesRequest(
    [property: Description("Claves de los archivos sobrantes que se quieren borrar, tal como salen en la revisión del almacén (hasta 500).")]
    IReadOnlyList<string> Keys);

// La página «Vídeos» del panel del administrador: todos los vídeos y la revisión del almacén (disco o R2).
public interface IVideoAdminRepository
{
    Task<AdminVideosDto> ListAsync(CancellationToken cancellationToken = default);
    Task<VideoStorageCheckDto> CheckStorageAsync(CancellationToken cancellationToken = default);
    Task<DeleteOrphanVideoFilesResultDto> DeleteOrphansAsync(DeleteOrphanVideoFilesRequest request, CancellationToken cancellationToken = default);
}

internal sealed class VideoAdminRepository(
    IQueryHandler<ListAdminVideosQuery, AdminVideosDto> list,
    IQueryHandler<CheckVideoStorageQuery, VideoStorageCheckDto> check,
    ICommandHandler<DeleteOrphanVideoFilesCommand, DeleteOrphanVideoFilesResultDto> deleteOrphans) : IVideoAdminRepository
{
    public Task<AdminVideosDto> ListAsync(CancellationToken cancellationToken = default) =>
        list.Handle(new ListAdminVideosQuery(), cancellationToken);

    public Task<VideoStorageCheckDto> CheckStorageAsync(CancellationToken cancellationToken = default) =>
        check.Handle(new CheckVideoStorageQuery(), cancellationToken);

    public Task<DeleteOrphanVideoFilesResultDto> DeleteOrphansAsync(DeleteOrphanVideoFilesRequest request, CancellationToken cancellationToken = default) =>
        deleteOrphans.Handle(new DeleteOrphanVideoFilesCommand(request.Keys ?? []), cancellationToken);
}
