using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Attendance;

namespace TercerTiempo.Repository.Attendance;

public interface IAttendanceRepository
{
    Task<ClubAttendanceDto> GetClubAttendanceAsync(Guid? teamId, CancellationToken cancellationToken = default);
    Task<MatchAttendanceDto> RecordAsync(Guid matchId, MatchAttendanceRequest request, CancellationToken cancellationToken = default);
    Task<MatchAttendanceDto> DeleteAsync(Guid matchId, CancellationToken cancellationToken = default);
    Task<AttendanceExportDto> ExportAsync(Guid? teamId, CancellationToken cancellationToken = default);

    Task<BoxOfficeDto> GetBoxOfficeAsync(BoxOfficeKey key, Guid? deviceId, CancellationToken cancellationToken = default);
    Task<BoxOfficeStampDto> GetBoxOfficeStampAsync(BoxOfficeKey key, CancellationToken cancellationToken = default);
    Task<BoxOfficeDto> SetTicketTypesAsync(Guid matchId, BoxOfficeTicketsRequest request, CancellationToken cancellationToken = default);
    Task<BoxOfficeDto> OpenAsync(BoxOfficeKey key, BoxOfficeOpenRequest? request, CancellationToken cancellationToken = default);
    Task<BoxOfficeEntriesResultDto> RecordEntriesAsync(BoxOfficeKey key, BoxOfficeEntriesRequest request, CancellationToken cancellationToken = default);
    Task<BoxOfficeDto> CloseAsync(BoxOfficeKey key, Guid? deviceId, CancellationToken cancellationToken = default);
    Task<BoxOfficeDto> CreateDoorLinkAsync(Guid matchId, CancellationToken cancellationToken = default);
    Task<BoxOfficeDto> RemoveDoorLinkAsync(Guid matchId, CancellationToken cancellationToken = default);
}

public sealed record MatchAttendanceRequest(
    [property: Description("Personas que entraron sin entrada (socios, invitados...).")]
    int FreeEntries,
    [property: Description("Un tipo de entrada por línea con su precio en céntimos y las vendidas (en total, también las de la puerta). Las líneas que no vienen se borran.")]
    IReadOnlyList<TicketSaleInput>? Tickets,
    string? Notes,
    [property: Description("La huella (stamp) de lo que se estaba corrigiendo: si ha cambiado entretanto, 409 attendance.changed.")]
    string? Stamp);

public sealed record BoxOfficeTicketsRequest(
    [property: Description("Los tipos de entrada con su precio; con el id de uno que ya estaba se cambia ese. Uno con entradas no se puede quitar.")]
    IReadOnlyList<TicketTypeInput> Tickets);

public sealed record BoxOfficeOpenRequest(
    [property: Description("Solo la cuenta del club: los tipos de entrada y precios con los que se abre (si no vienen, los que ya tuviera).")]
    IReadOnlyList<TicketTypeInput>? Tickets,
    [property: Description("El móvil que la abre, para sus cifras.")]
    Guid? DeviceId);

public sealed record BoxOfficeEntriesRequest(
    [property: Description("Identificador del móvil que apunta (uno por navegador): sus cifras y las de las otras puertas.")]
    Guid DeviceId,
    [property: Description("Los toques en orden, hasta 500 de una vez.")]
    IReadOnlyList<BoxOfficeOperationInput> Operations);

internal sealed class AttendanceRepository(
    IQueryHandler<GetClubAttendanceQuery, ClubAttendanceDto> getAttendance,
    ICommandHandler<RecordMatchAttendanceCommand, MatchAttendanceDto> record,
    ICommandHandler<DeleteMatchAttendanceCommand, MatchAttendanceDto> delete,
    IQueryHandler<ExportClubAttendanceQuery, AttendanceExportDto> export,
    IQueryHandler<GetBoxOfficeQuery, BoxOfficeDto> getBoxOffice,
    IQueryHandler<GetBoxOfficeStampQuery, BoxOfficeStampDto> getStamp,
    ICommandHandler<SetBoxOfficeTicketsCommand, BoxOfficeDto> setTickets,
    ICommandHandler<OpenBoxOfficeCommand, BoxOfficeDto> open,
    ICommandHandler<RecordBoxOfficeEntriesCommand, BoxOfficeEntriesResultDto> entries,
    ICommandHandler<CloseBoxOfficeCommand, BoxOfficeDto> close,
    ICommandHandler<CreateDoorLinkCommand, BoxOfficeDto> createDoorLink,
    ICommandHandler<RemoveDoorLinkCommand, BoxOfficeDto> removeDoorLink) : IAttendanceRepository
{
    public Task<ClubAttendanceDto> GetClubAttendanceAsync(Guid? teamId, CancellationToken cancellationToken = default) =>
        getAttendance.Handle(new GetClubAttendanceQuery(teamId), cancellationToken);

    public Task<MatchAttendanceDto> RecordAsync(Guid matchId, MatchAttendanceRequest request, CancellationToken cancellationToken = default) =>
        record.Handle(new RecordMatchAttendanceCommand(matchId, request.FreeEntries, request.Tickets, request.Notes, request.Stamp), cancellationToken);

    public Task<MatchAttendanceDto> DeleteAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        delete.Handle(new DeleteMatchAttendanceCommand(matchId), cancellationToken);

    public Task<AttendanceExportDto> ExportAsync(Guid? teamId, CancellationToken cancellationToken = default) =>
        export.Handle(new ExportClubAttendanceQuery(teamId), cancellationToken);

    public Task<BoxOfficeDto> GetBoxOfficeAsync(BoxOfficeKey key, Guid? deviceId, CancellationToken cancellationToken = default) =>
        getBoxOffice.Handle(new GetBoxOfficeQuery(key, deviceId), cancellationToken);

    public Task<BoxOfficeStampDto> GetBoxOfficeStampAsync(BoxOfficeKey key, CancellationToken cancellationToken = default) =>
        getStamp.Handle(new GetBoxOfficeStampQuery(key), cancellationToken);

    public Task<BoxOfficeDto> SetTicketTypesAsync(Guid matchId, BoxOfficeTicketsRequest request, CancellationToken cancellationToken = default) =>
        setTickets.Handle(new SetBoxOfficeTicketsCommand(matchId, request.Tickets), cancellationToken);

    public Task<BoxOfficeDto> OpenAsync(BoxOfficeKey key, BoxOfficeOpenRequest? request, CancellationToken cancellationToken = default) =>
        open.Handle(new OpenBoxOfficeCommand(key, request?.Tickets, request?.DeviceId), cancellationToken);

    public Task<BoxOfficeEntriesResultDto> RecordEntriesAsync(BoxOfficeKey key, BoxOfficeEntriesRequest request, CancellationToken cancellationToken = default) =>
        entries.Handle(new RecordBoxOfficeEntriesCommand(key, request.DeviceId, request.Operations), cancellationToken);

    public Task<BoxOfficeDto> CloseAsync(BoxOfficeKey key, Guid? deviceId, CancellationToken cancellationToken = default) =>
        close.Handle(new CloseBoxOfficeCommand(key, deviceId), cancellationToken);

    public Task<BoxOfficeDto> CreateDoorLinkAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        createDoorLink.Handle(new CreateDoorLinkCommand(matchId), cancellationToken);

    public Task<BoxOfficeDto> RemoveDoorLinkAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        removeDoorLink.Handle(new RemoveDoorLinkCommand(matchId), cancellationToken);
}
