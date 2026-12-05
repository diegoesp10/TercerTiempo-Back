using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Abstractions.Teams;
using Atilen.Application.Clubs.ManageTeams;
using Atilen.Application.Coaches;
using Atilen.Application.Coaches.Appointments;
using Atilen.Application.Coaches.Photos;
using Atilen.Application.Coaches.Profile;

namespace Atilen.Repository.Coaches;

public interface ICoachesRepository
{
    Task<CoachDto> RedeemAppointmentAsync(RedeemAppointmentCommand command, CancellationToken cancellationToken = default);
    Task<CoachProfileDto> GetProfileAsync(Guid coachId, CancellationToken cancellationToken = default);
    Task<CoachDto> UploadPhotoAsync(CrestUpload file, CancellationToken cancellationToken = default);
    Task<CoachDto> DeletePhotoAsync(CancellationToken cancellationToken = default);
    Task<CrestFile?> OpenPhotoAsync(Guid coachId, CancellationToken cancellationToken = default);
}

internal sealed class CoachesRepository(
    ICommandHandler<RedeemAppointmentCommand, CoachDto> redeem,
    IQueryHandler<GetCoachProfileQuery, CoachProfileDto> profile,
    ICommandHandler<UploadMyCoachPhotoCommand, CoachDto> uploadPhoto,
    ICommandHandler<DeleteMyCoachPhotoCommand, CoachDto> deletePhoto,
    IQueryHandler<OpenCoachPhotoQuery, CrestFile?> openPhoto) : ICoachesRepository
{
    public Task<CoachDto> RedeemAppointmentAsync(RedeemAppointmentCommand command, CancellationToken cancellationToken = default) =>
        redeem.Handle(command, cancellationToken);

    public Task<CoachProfileDto> GetProfileAsync(Guid coachId, CancellationToken cancellationToken = default) =>
        profile.Handle(new GetCoachProfileQuery(coachId), cancellationToken);

    public Task<CoachDto> UploadPhotoAsync(CrestUpload file, CancellationToken cancellationToken = default) =>
        uploadPhoto.Handle(new UploadMyCoachPhotoCommand(file), cancellationToken);

    public Task<CoachDto> DeletePhotoAsync(CancellationToken cancellationToken = default) =>
        deletePhoto.Handle(new DeleteMyCoachPhotoCommand(), cancellationToken);

    public Task<CrestFile?> OpenPhotoAsync(Guid coachId, CancellationToken cancellationToken = default) =>
        openPhoto.Handle(new OpenCoachPhotoQuery(coachId), cancellationToken);
}
