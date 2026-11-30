using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Attendance;

namespace TercerTiempo.Repository.Attendance;

public interface IAttendanceRepository
{
    Task<ClubAttendanceDto> GetClubAttendanceAsync(Guid? teamId, CancellationToken cancellationToken = default);
    Task<MatchAttendanceDto> RecordAsync(Guid matchId, MatchAttendanceRequest request, CancellationToken cancellationToken = default);
    Task<MatchAttendanceDto> DeleteAsync(Guid matchId, Guid? teamId, CancellationToken cancellationToken = default);
    Task<AttendanceExportDto> ExportAsync(Guid? teamId, bool homeOnly, CancellationToken cancellationToken = default);
}

public sealed record MatchAttendanceRequest(
    [property: Description("El equipo del club en ese partido; solo hace falta si se enfrentan dos equipos del club.")]
    Guid? TeamId,
    [property: Description("Personas que vinieron (con o sin entrada); null = sin contar.")]
    int? Spectators,
    [property: Description("Un tipo de entrada por línea (general, socios, invitaciones...) con su precio en céntimos y las vendidas. Sustituye a las que hubiera.")]
    IReadOnlyList<TicketSaleInput>? Tickets,
    string? Notes);

internal sealed class AttendanceRepository(
    IQueryHandler<GetClubAttendanceQuery, ClubAttendanceDto> getAttendance,
    ICommandHandler<RecordMatchAttendanceCommand, MatchAttendanceDto> record,
    ICommandHandler<DeleteMatchAttendanceCommand, MatchAttendanceDto> delete,
    IQueryHandler<ExportClubAttendanceQuery, AttendanceExportDto> export) : IAttendanceRepository
{
    public Task<ClubAttendanceDto> GetClubAttendanceAsync(Guid? teamId, CancellationToken cancellationToken = default) =>
        getAttendance.Handle(new GetClubAttendanceQuery(teamId), cancellationToken);

    public Task<MatchAttendanceDto> RecordAsync(Guid matchId, MatchAttendanceRequest request, CancellationToken cancellationToken = default) =>
        record.Handle(new RecordMatchAttendanceCommand(matchId, request.TeamId, request.Spectators, request.Tickets, request.Notes), cancellationToken);

    public Task<MatchAttendanceDto> DeleteAsync(Guid matchId, Guid? teamId, CancellationToken cancellationToken = default) =>
        delete.Handle(new DeleteMatchAttendanceCommand(matchId, teamId), cancellationToken);

    public Task<AttendanceExportDto> ExportAsync(Guid? teamId, bool homeOnly, CancellationToken cancellationToken = default) =>
        export.Handle(new ExportClubAttendanceQuery(teamId, homeOnly), cancellationToken);
}
