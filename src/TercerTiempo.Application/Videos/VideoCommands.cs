using FluentValidation;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Passes;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Videos;

public sealed record UploadMatchVideoCommand(Guid SquadId, Guid MatchId, VideoPart Part, VideoUpload File) : ICommand<MatchVideoDto>;

internal sealed class UploadMatchVideoValidator : AbstractValidator<UploadMatchVideoCommand>
{
    public UploadMatchVideoValidator(IOptions<VideoOptions> options)
    {
        var settings = options.Value;

        RuleFor(x => x.SquadId).NotEmpty();
        RuleFor(x => x.MatchId).NotEmpty();
        RuleFor(x => x.Part).IsInEnum();
        RuleFor(x => x.File).NotNull();
        RuleFor(x => x.File.FileName).NotEmpty().MaximumLength(MatchVideo.MaxFileNameLength);
        RuleFor(x => x.File.ContentType)
            .Must(ct => settings.AllowedContentTypes.Contains(ct, StringComparer.OrdinalIgnoreCase))
            .WithCatalogMessage(ErrorCode.VideoFormatNotAllowed, string.Join(", ", settings.AllowedContentTypes));
        RuleFor(x => x.File.Length)
            .GreaterThanOrEqualTo(MatchVideo.MinSizeBytes).WithCatalogMessage(ErrorCode.FileEmpty)
            .LessThanOrEqualTo(settings.MaxSizeBytes).WithCatalogMessage(ErrorCode.VideoTooLarge, settings.MaxSizeMb);
    }
}

internal sealed class UploadMatchVideoHandler(
    ICurrentUser currentUser,
    ICoachStore coaches,
    IClubStore clubs,
    ISquadStore squads,
    IMatchStore matches,
    ITeamStore teams,
    IMatchVideoStore videos,
    IVideoStorage storage,
    IVideoProcessingSignal processing,
    ILicenseGate gate,
    ClubVideoSpace space,
    VideoStorageAlerts storageAlerts,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<UploadMatchVideoCommand, MatchVideoDto>
{
    public async Task<MatchVideoDto> Handle(UploadMatchVideoCommand command, CancellationToken cancellationToken)
    {
        var squad = await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, command.SquadId, clock, cancellationToken);
        var uploader = await VideoManagers.CurrentAsync(currentUser, coaches, clubs, cancellationToken);

        var match = await VideoUploads.MatchOfSquadAsync(squad, command.MatchId, matches, clock, cancellationToken);

        await VideoUploads.EnsurePartAvailableAsync(squad, match.Id, command.Part, videos, cancellationToken);
        var room = await ClubVideoSpaceGuard.EnsureRoomAsync(squad, command.File.Length, clubs, gate, space, storageAlerts, unitOfWork, cancellationToken);

        var title = await MatchVideoNames.TitleAsync(match, command.Part, teams, cancellationToken);
        var name = await VideoObjectNames.ForAsync(squad.TeamId, match, command.Part, MatchVideoNames.Extension(command.File.FileName, command.File.ContentType), clubs, teams, cancellationToken);
        var storageKey = await storage.SaveAsync(command.File.Content, command.File.Length, name, command.File.ContentType.ToLowerInvariant(), cancellationToken);

        var video = MatchVideo.Upload(
            squad.Id, squad.TeamId, match.Id, match.SeasonId, uploader.CoachId, command.Part,
            title, MatchVideoNames.FileName(title, command.File.FileName, command.File.ContentType), command.File.ContentType, command.File.Length, storageKey,
            clock.GetUtcNow(), uploader.ClubId);

        videos.Add(video);
        await storageAlerts.SyncAsync(room.Club, room.SpaceAfter, cancellationToken);
        await VideoUploads.SaveOrDiscardAsync(unitOfWork, storage, storageKey, cancellationToken);
        processing.Wake();

        var team = await teams.GetByIdAsync(squad.TeamId, cancellationToken);
        return VideoMapper.ToDto(video, team?.Name ?? "Equipo", uploader.Name, VideoAccessLevel.Owner, canDownload: true, canDelete: true, uploadedByMe: true,
            views: 0, canSeeViewers: true);
    }
}

public sealed record DeleteVideoCommand(Guid VideoId) : ICommand<bool>;

internal sealed class DeleteVideoValidator : AbstractValidator<DeleteVideoCommand>
{
    public DeleteVideoValidator() => RuleFor(x => x.VideoId).NotEmpty();
}

internal sealed class DeleteVideoHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    IMatchVideoStore videos,
    IMatchVideoAnalysisStore analyses,
    IMatchVideoViewStore views,
    IVideoStorage storage,
    IVideoProcessingSignal processing,
    VideoStorageAlerts storageAlerts,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<DeleteVideoCommand, bool>
{
    public async Task<bool> Handle(DeleteVideoCommand command, CancellationToken cancellationToken)
    {
        var video = await videos.GetByIdAsync(command.VideoId, cancellationToken);
        if (video is null || video.IsDeleted)
            throw new NotFoundException(ErrorCode.VideoNotFound, command.VideoId);

        await Resolvers.SquadForStaffAsync(squads, currentUser, clubs, video.SquadId, clock, cancellationToken);

        video.Delete(clock.GetUtcNow());
        // Con el vídeo se va su análisis: la propuesta y los recortes de los jugadores.
        if (await analyses.GetByVideoAsync(video.Id, cancellationToken) is { } analyzed)
            analyses.Remove(analyzed);
        // Y quién lo había visto: sin el vídeo ya no hace falta guardarlo.
        foreach (var view in await views.GetByVideoAsync(video.Id, cancellationToken))
            views.Remove(view);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        // Si se estaba comprimiendo, el compresor para y descarta lo suyo; el archivo que se servía se borra aquí. Si se
        // estaba analizando, el trabajador de análisis lo nota en unos segundos (su fila ya no está) y para; la copia que
        // guarda en su equipo la borra él al preguntar por los vídeos que ya no existen.
        processing.Cancel(video.Id);
        // El vídeo ya está borrado para todos: si R2 falla al quitar el archivo, la respuesta no puede ser un error (el club
        // volvería a intentarlo y recibiría «no encontrado»); queda un sobrante en el bucket, que la revisión del almacén
        // del administrador encuentra.
        await BestEffortAsync(() => storage.DeleteAsync(video.StorageKey, CancellationToken.None));
        // Con menos ocupado, el aviso de poco espacio del club puede dejar de aplicar (si falla, lo pone al día el trabajo
        // de los avisos).
        await BestEffortAsync(async () =>
        {
            await storageAlerts.SyncTeamAsync(video.TeamId, CancellationToken.None);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        });

        return true;
    }

    private static async Task BestEffortAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception)
        {
            // Ver arriba: el borrado lógico ya está guardado.
        }
    }
}

public sealed record IssueVideoTicketCommand(Guid VideoId, bool Download = false) : ICommand<VideoTicketDto>;

internal sealed class IssueVideoTicketValidator : AbstractValidator<IssueVideoTicketCommand>
{
    public IssueVideoTicketValidator() => RuleFor(x => x.VideoId).NotEmpty();
}

internal sealed class IssueVideoTicketHandler(
    ICurrentUser currentUser,
    ISquadStore squads,
    IClubStore clubs,
    IMatchVideoStore videos,
    IMatchPassStore passes,
    IVideoTickets tickets,
    TimeProvider clock) : ICommandHandler<IssueVideoTicketCommand, VideoTicketDto>
{
    public async Task<VideoTicketDto> Handle(IssueVideoTicketCommand command, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } userId)
            throw new UnauthenticatedException();

        var video = await videos.GetByIdAsync(command.VideoId, cancellationToken);
        if (video is null || video.IsDeleted)
            throw new NotFoundException(ErrorCode.VideoNotFound, command.VideoId);

        var ownerSquad = await squads.GetByIdAsync(video.SquadId, cancellationToken);
        var pass = await PassAccess.ForAsync(currentUser, video.SquadId, video.MatchId, passes, cancellationToken);
        var clubOwner = ownerSquad is not null && await SquadAccess.IsClubOfAsync(ownerSquad, currentUser, clubs, cancellationToken);
        var level = VideoAccess.LevelFor(video, ownerSquad, currentUser, pass, clock, clubOwner);

        if (!VideoAccess.CanWatch(level))
            throw level == VideoAccessLevel.Locked ? new ForbiddenException(ErrorCode.VideoLocked) : new ForbiddenException(ErrorCode.VideoNotAllowed);

        if (command.Download)
        {
            var manager = ownerSquad is not null && (clubOwner || SquadAccess.IsStaff(ownerSquad, currentUser, clock));
            if (!VideoAccess.CanDownload(level, manager, pass))
                throw new ForbiddenException(ErrorCode.VideoDownloadDenied);
        }

        var (ticket, expiresAt) = tickets.Issue(video.Id, userId, command.Download);
        return new VideoTicketDto(video.Id, ticket, expiresAt);
    }
}
