using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Matches;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Attendance;

// La taquilla en directo: el día del partido se abre, quien está en la puerta va tocando un botón por cada persona que entra
// (con su tipo de entrada o sin entrada) y al acabar se cierra, y el partido queda apuntado. Puede llevarla la cuenta del
// club o quien tenga el enlace de la puerta, desde uno o varios móviles a la vez: cada toque lleva su identificador, así que
// los reintentos y las colas sin cobertura no cuentan nada dos veces y dos puertas no se pisan.

public enum BoxOfficeStatus
{
    NotOpened,
    Open,
    Closed,
}

public enum BoxOfficeOperationKind
{
    Enter,
    Undo,
}

// Quién lleva la taquilla en esta petición: la cuenta del club (por el partido) o quien tiene el enlace de la puerta.
public abstract record BoxOfficeKey
{
    private BoxOfficeKey() { }

    public sealed record OfClub(Guid MatchId) : BoxOfficeKey;

    public sealed record OfDoor(string Token) : BoxOfficeKey;
}

[Description("Un tipo de entrada en la taquilla en directo: cuántas lleva (a mano y en la puerta), lo que suman y cuántas ha apuntado este móvil.")]
public sealed record BoxOfficeTicketDto(Guid Id, string Name, int PriceCents, int Count, long AmountCents, int Mine);

public sealed record BoxOfficeDto(
    Guid MatchId,
    string TeamName,
    MatchDto Match,
    string Currency,
    [property: Description("NotOpened (sin abrir), Open (abierta) o Closed (cerrada).")]
    BoxOfficeStatus Status,
    [property: Description("Ahora se puede abrir: el día del partido. La cuenta del club también la vuelve a abrir si se cerró; con el enlace de la puerta, solo la primera vez.")]
    bool CanOpen,
    [property: Description("La mira quien tiene el enlace de la puerta (sin cuenta).")]
    bool ByDoor,
    DateTimeOffset? OpenedAt,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<BoxOfficeTicketDto> Tickets,
    [property: Description("Personas sin entrada (socios, invitados...).")]
    int FreeEntries,
    int FreeEntriesMine,
    [property: Description("Personas que han entrado: con entrada y sin ella.")]
    int People,
    long RevenueCents,
    [property: Description("Lo apuntado desde este móvil (deviceId): para cuadrar la caja de cada puerta.")]
    int PeopleMine,
    long RevenueMineCents,
    [property: Description("Otros móviles que han apuntado entradas en el último cuarto de hora (las otras puertas).")]
    int OtherDevices,
    [property: Description("Huella: cambia con cualquier toque, «Deshacer» o cambio de la taquilla.")]
    string Stamp,
    [property: Description("Código del enlace de la puerta; solo para la cuenta del club.")]
    string? DoorToken,
    [property: Description("Último día en que vale el enlace de la puerta (el siguiente al del partido).")]
    DateOnly? DoorLinkLastDay,
    [property: Description("Si es un partido propio del club (amistoso, copa, torneo u otro): su tipo, rival y nombre; null en los de liga.")]
    OwnMatchDto? Own = null);

public sealed record BoxOfficeStampDto(string Stamp);

[Description("Un tipo de entrada y su precio en céntimos; con el id de uno que ya estaba se cambia ese (y conserva sus entradas).")]
public sealed record TicketTypeInput(Guid? Id, string Name, int PriceCents);

[Description("Un toque en la puerta (Enter: una persona, con ticketId o sin entrada) o un «Deshacer» (Undo: el toque con ese id). At es la hora del móvil.")]
public sealed record BoxOfficeOperationInput(Guid Id, BoxOfficeOperationKind Kind, Guid? TicketId, DateTimeOffset At);

[Description("Un toque que no se ha guardado y por qué (código del catálogo de errores).")]
public sealed record RejectedOperationDto(Guid Id, string Code);

public sealed record BoxOfficeEntriesResultDto(BoxOfficeDto BoxOffice, IReadOnlyList<RejectedOperationDto> Rejected);

public sealed record GetBoxOfficeQuery(BoxOfficeKey Key, Guid? DeviceId) : IQuery<BoxOfficeDto>;

public sealed record GetBoxOfficeStampQuery(BoxOfficeKey Key) : IQuery<BoxOfficeStampDto>;

public sealed record SetBoxOfficeTicketsCommand(Guid MatchId, IReadOnlyList<TicketTypeInput> Tickets) : ICommand<BoxOfficeDto>;

public sealed record OpenBoxOfficeCommand(BoxOfficeKey Key, IReadOnlyList<TicketTypeInput>? Tickets, Guid? DeviceId) : ICommand<BoxOfficeDto>;

public sealed record RecordBoxOfficeEntriesCommand(BoxOfficeKey Key, Guid DeviceId, IReadOnlyList<BoxOfficeOperationInput> Operations)
    : ICommand<BoxOfficeEntriesResultDto>;

public sealed record CloseBoxOfficeCommand(BoxOfficeKey Key, Guid? DeviceId) : ICommand<BoxOfficeDto>;

public sealed record CreateDoorLinkCommand(Guid MatchId) : ICommand<BoxOfficeDto>;

public sealed record RemoveDoorLinkCommand(Guid MatchId) : ICommand<BoxOfficeDto>;

internal static class TicketTypeRules
{
    public static IReadOnlyList<TicketTypeDraft> Drafts(IReadOnlyList<TicketTypeInput> tickets) =>
        tickets.Select(t => new TicketTypeDraft(t.Name, t.PriceCents, t.Id)).ToList();
}

internal sealed class TicketTypeInputValidator : AbstractValidator<TicketTypeInput>
{
    public TicketTypeInputValidator()
    {
        RuleFor(t => t.Name).NotEmpty().MaximumLength(MatchAttendance.MaxTicketNameLength);
        RuleFor(t => t.PriceCents).InclusiveBetween(0, MatchAttendance.MaxPriceCents);
    }
}

internal sealed class SetBoxOfficeTicketsValidator : AbstractValidator<SetBoxOfficeTicketsCommand>
{
    public SetBoxOfficeTicketsValidator()
    {
        RuleFor(x => x.MatchId).NotEmpty();
        RuleFor(x => x.Tickets).NotNull();
        RuleFor(x => x.Tickets.Count).LessThanOrEqualTo(MatchAttendance.MaxTicketTypes).When(x => x.Tickets is not null).OverridePropertyName("tickets");
        RuleForEach(x => x.Tickets).SetValidator(new TicketTypeInputValidator());
    }
}

internal sealed class OpenBoxOfficeValidator : AbstractValidator<OpenBoxOfficeCommand>
{
    public OpenBoxOfficeValidator()
    {
        RuleFor(x => x.Tickets!.Count).LessThanOrEqualTo(MatchAttendance.MaxTicketTypes).When(x => x.Tickets is not null).OverridePropertyName("tickets");
        RuleForEach(x => x.Tickets).SetValidator(new TicketTypeInputValidator());
    }
}

internal sealed class RecordBoxOfficeEntriesValidator : AbstractValidator<RecordBoxOfficeEntriesCommand>
{
    // Lo que puede juntar un móvil en su cola sin cobertura y mandar de una vez.
    public const int MaxOperations = 500;

    public RecordBoxOfficeEntriesValidator()
    {
        RuleFor(x => x.DeviceId).NotEmpty();
        RuleFor(x => x.Operations).NotNull();
        RuleFor(x => x.Operations.Count).InclusiveBetween(1, MaxOperations).When(x => x.Operations is not null).OverridePropertyName("operations");
        RuleForEach(x => x.Operations).ChildRules(operation =>
        {
            operation.RuleFor(o => o.Id).NotEmpty();
            operation.RuleFor(o => o.Kind).IsInEnum();
        });
    }
}

internal sealed record BoxOfficeTarget(Club Club, HomeFixture Match, Guid TeamId, MatchAttendance? Attendance, bool ByDoor);

internal sealed class BoxOfficeAccess(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate licenses,
    HomeFixtures fixtures,
    IMatchAttendanceStore attendances,
    TimeProvider clock)
{
    public async Task<BoxOfficeTarget> ResolveAsync(BoxOfficeKey key, CancellationToken cancellationToken) => key switch
    {
        BoxOfficeKey.OfClub club => await OfClubAsync(club.MatchId, cancellationToken),
        BoxOfficeKey.OfDoor door => await OfDoorAsync(door.Token, cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    // La cuenta del club, con su licencia, y solo para los partidos en casa de sus equipos (de liga o propios).
    private async Task<BoxOfficeTarget> OfClubAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var club = await ClubAttendance.LicensedClubAsync(currentUser, clubs, licenses, clock, cancellationToken);
        var (match, teamId) = await fixtures.OfClubAsync(club, matchId, cancellationToken);
        return new(club, match, teamId, await attendances.GetAsync(club.Id, match.Id, cancellationToken), ByDoor: false);
    }

    // Con el enlace de la puerta, sin cuenta: solo esa taquilla, mientras el club no lo quite, tenga su licencia, siga con el
    // equipo y no haya pasado el día siguiente al del partido. Cualquier otro caso es un enlace que no vale, sin más detalle.
    private async Task<BoxOfficeTarget> OfDoorAsync(string token, CancellationToken cancellationToken)
    {
        var code = (token ?? string.Empty).Trim().ToUpperInvariant();
        var attendance = code.Length == MatchAttendance.DoorTokenLength ? await attendances.GetByDoorTokenAsync(code, cancellationToken) : null;
        var match = attendance is null ? null : await fixtures.FindAsync(attendance.EventId, cancellationToken);
        var club = attendance is null ? null : await clubs.GetByIdAsync(attendance.ClubId, cancellationToken);
        if (attendance is null || match is null || club is null
            || match.HomeTeamId != attendance.TeamId
            || club.Teams.All(t => t.TeamId != attendance.TeamId)
            || SpainTime.Today(clock.GetUtcNow()) > MatchAttendance.DoorLinkLastDay(match.KickoffAt))
            throw new NotFoundException(ErrorCode.AttendanceDoorLinkInvalid);

        await ClubAttendance.EnsureLicensedAsync(club, licenses, clock, cancellationToken);
        return new(club, match, attendance.TeamId, attendance, ByDoor: true);
    }
}

internal sealed class BoxOfficeView(IMatchAttendanceStore attendances, ITeamStore teams, TimeProvider clock)
{
    // Las otras puertas: los móviles que han apuntado entradas en el último cuarto de hora.
    private static readonly TimeSpan RecentDevices = TimeSpan.FromMinutes(15);

    public async Task<BoxOfficeDto> BuildAsync(BoxOfficeTarget target, Guid? deviceId, CancellationToken cancellationToken)
    {
        var (match, attendance) = (target.Match, target.Attendance);
        var now = clock.GetUtcNow();
        var entries = attendance is null
            ? AttendanceEntryTotals.None
            : (await attendances.EntryTotalsAsync([attendance.Id], deviceId, cancellationToken)).GetValueOrDefault(attendance.Id, AttendanceEntryTotals.None);
        var others = attendance is { IsOpen: true }
            ? await attendances.OtherDevicesSinceAsync(attendance.Id, deviceId, now - RecentDevices, cancellationToken)
            : 0;
        var teamMap = await ClubAttendance.TeamsOfAsync([match], teams, cancellationToken);

        var tickets = (attendance?.Tickets ?? [])
            .OrderBy(t => t.Order)
            .Select(t =>
            {
                var count = t.Sold + entries.Of(t.Id);
                return new BoxOfficeTicketDto(t.Id, t.Name, t.PriceCents, count, (long)t.PriceCents * count, entries.MineOf(t.Id));
            })
            .ToList();
        var free = (attendance?.FreeEntries ?? 0) + entries.Free;
        var status = attendance?.OpenedAt is null ? BoxOfficeStatus.NotOpened : attendance.IsOpen ? BoxOfficeStatus.Open : BoxOfficeStatus.Closed;
        var opens = MatchAttendance.OpensFor(match.KickoffAt, match.Status, now);
        var canOpen = target.ByDoor ? opens && status == BoxOfficeStatus.NotOpened : opens && status != BoxOfficeStatus.Open;

        return new BoxOfficeDto(
            match.Id,
            teamMap.GetValueOrDefault(target.TeamId)?.Name ?? string.Empty,
            match.ToDto(teamMap),
            ClubAttendance.Currency,
            status,
            canOpen,
            target.ByDoor,
            attendance?.OpenedAt,
            attendance?.ClosedAt,
            tickets,
            free,
            entries.FreeMine,
            free + tickets.Sum(t => t.Count),
            tickets.Sum(t => t.AmountCents),
            entries.FreeMine + tickets.Sum(t => t.Mine),
            tickets.Sum(t => (long)t.PriceCents * t.Mine),
            others,
            ClubAttendance.StampOf(attendance, entries.Stamp),
            target.ByDoor ? null : attendance?.DoorToken,
            attendance?.DoorToken is null ? null : MatchAttendance.DoorLinkLastDay(match.KickoffAt),
            match.OwnDto);
    }
}

internal sealed class GetBoxOfficeHandler(BoxOfficeAccess access, BoxOfficeView view) : IQueryHandler<GetBoxOfficeQuery, BoxOfficeDto>
{
    public async Task<BoxOfficeDto> Handle(GetBoxOfficeQuery query, CancellationToken cancellationToken) =>
        await view.BuildAsync(await access.ResolveAsync(query.Key, cancellationToken), query.DeviceId, cancellationToken);
}

// La huella sola, para que los móviles de la puerta y la página del club pregunten a menudo sin pedirlo todo.
internal sealed class GetBoxOfficeStampHandler(BoxOfficeAccess access, IMatchAttendanceStore attendances)
    : IQueryHandler<GetBoxOfficeStampQuery, BoxOfficeStampDto>
{
    public async Task<BoxOfficeStampDto> Handle(GetBoxOfficeStampQuery query, CancellationToken cancellationToken)
    {
        var attendance = (await access.ResolveAsync(query.Key, cancellationToken)).Attendance;
        var entries = attendance is null ? AttendanceEntryStamp.None : await attendances.EntryStampAsync(attendance.Id, cancellationToken);
        return new BoxOfficeStampDto(ClubAttendance.StampOf(attendance, entries));
    }
}

// Preparar la taquilla (o cambiarla con ella abierta): los tipos de entrada y sus precios. Solo la cuenta del club. Cerrada,
// lo que haya que cambiar se corrige a mano.
internal sealed class SetBoxOfficeTicketsHandler(
    BoxOfficeAccess access,
    BoxOfficeView view,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<SetBoxOfficeTicketsCommand, BoxOfficeDto>
{
    public async Task<BoxOfficeDto> Handle(SetBoxOfficeTicketsCommand command, CancellationToken cancellationToken)
    {
        var target = await access.ResolveAsync(new BoxOfficeKey.OfClub(command.MatchId), cancellationToken);
        if (target.Match.Status == MatchStatus.Cancelled)
            throw new ConflictException(ErrorCode.AttendanceNotMatchDay);
        var attendance = target.Attendance;
        if (attendance is { IsOpen: false, OpenedAt: not null })
            throw new ConflictException(ErrorCode.AttendanceBoxOfficeClosed);

        var now = clock.GetUtcNow();
        if (attendance is null)
        {
            attendance = target.Match.NewAttendance(target.Club.Id, target.TeamId, now);
            attendances.Add(attendance);
        }
        var live = attendance.OpenedAt is null
            ? AttendanceEntryTotals.None
            : (await attendances.EntryTotalsAsync([attendance.Id], null, cancellationToken)).GetValueOrDefault(attendance.Id, AttendanceEntryTotals.None);
        attendance.SetTicketTypes(TicketTypeRules.Drafts(command.Tickets), live.Of, now);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await view.BuildAsync(target with { Attendance = attendance }, null, cancellationToken);
    }
}

// Iniciar la recaudación el día del partido. La cuenta del club puede traer los tipos y precios (lo que prepara en ese
// momento) y volver a abrirla si se cerró antes de tiempo; con el enlace de la puerta se abre con lo que el club preparó y
// solo la primera vez (si alguien la cerró, la vuelve a abrir el club).
internal sealed class OpenBoxOfficeHandler(
    BoxOfficeAccess access,
    BoxOfficeView view,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<OpenBoxOfficeCommand, BoxOfficeDto>
{
    public async Task<BoxOfficeDto> Handle(OpenBoxOfficeCommand command, CancellationToken cancellationToken)
    {
        var target = await access.ResolveAsync(command.Key, cancellationToken);
        var now = clock.GetUtcNow();
        if (!MatchAttendance.OpensFor(target.Match.KickoffAt, target.Match.Status, now))
            throw new ConflictException(ErrorCode.AttendanceNotMatchDay);

        var attendance = target.Attendance;
        if (target.ByDoor && attendance is { OpenedAt: not null, IsOpen: false })
            throw new ConflictException(ErrorCode.AttendanceBoxOfficeClosed);
        var wasOpen = attendance?.IsOpen == true;
        if (attendance is null)
        {
            attendance = target.Match.NewAttendance(target.Club.Id, target.TeamId, now);
            attendances.Add(attendance);
        }
        var newTickets = target.ByDoor ? null : command.Tickets;
        if (newTickets is not null)
        {
            var live = attendance.OpenedAt is null
                ? AttendanceEntryTotals.None
                : (await attendances.EntryTotalsAsync([attendance.Id], null, cancellationToken)).GetValueOrDefault(attendance.Id, AttendanceEntryTotals.None);
            attendance.SetTicketTypes(TicketTypeRules.Drafts(newTickets), live.Of, now);
        }
        attendance.Open(now);
        if (!wasOpen || newTickets is not null)
            await unitOfWork.SaveChangesAsync(cancellationToken);

        return await view.BuildAsync(target with { Attendance = attendance }, command.DeviceId, cancellationToken);
    }
}

// Los toques de la puerta, de uno en uno o la cola entera de un móvil que se quedó sin cobertura, en orden. Un toque que ya
// estaba (un reintento) no cuenta otra vez; «Deshacer» de uno que no está (no llegó a guardarse o ya se corrigió) no hace
// nada. Lo que no se puede guardar (la taquilla ya cerrada, un tipo de entrada que se quitó) vuelve en Rejected y el resto
// se guarda igual.
internal sealed class RecordBoxOfficeEntriesHandler(
    BoxOfficeAccess access,
    BoxOfficeView view,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RecordBoxOfficeEntriesCommand, BoxOfficeEntriesResultDto>
{
    public async Task<BoxOfficeEntriesResultDto> Handle(RecordBoxOfficeEntriesCommand command, CancellationToken cancellationToken)
    {
        var target = await access.ResolveAsync(command.Key, cancellationToken);
        var attendance = target.Attendance;
        if (attendance?.OpenedAt is null)
            throw new ConflictException(ErrorCode.AttendanceNotOpened);

        var now = clock.GetUtcNow();
        var known = (await attendances.GetEntriesAsync(command.Operations.Select(o => o.Id).Distinct().ToList(), cancellationToken))
            .ToDictionary(e => e.Id);
        var rejected = new List<RejectedOperationDto>();
        var changed = false;
        foreach (var operation in command.Operations)
        {
            // Un móvil con la hora adelantada no puede colar un toque después del cierre.
            var madeAt = operation.At > now ? now : operation.At;
            var entry = known.GetValueOrDefault(operation.Id);
            if (entry is not null && entry.AttendanceId != attendance.Id)
            {
                rejected.Add(new(operation.Id, ErrorCode.AttendanceUnknownEntry));
                continue;
            }
            try
            {
                if (operation.Kind == BoxOfficeOperationKind.Enter)
                {
                    if (entry is not null) continue;
                    var created = attendance.Enter(operation.Id, operation.TicketId, command.DeviceId, madeAt, now);
                    attendances.AddEntry(created);
                    known[created.Id] = created;
                    changed = true;
                }
                else if (entry is { UndoneAt: null })
                {
                    attendance.Undo(entry, madeAt, now);
                    changed = true;
                }
            }
            catch (DomainException e)
            {
                rejected.Add(new(operation.Id, e.Code));
            }
        }
        if (changed)
            await unitOfWork.SaveChangesAsync(cancellationToken);

        return new BoxOfficeEntriesResultDto(await view.BuildAsync(target, command.DeviceId, cancellationToken), rejected);
    }
}

// Cerrar la taquilla deja el partido apuntado con lo contado. Puede cerrarla cualquiera que la lleve: también se cierra para
// las otras puertas.
internal sealed class CloseBoxOfficeHandler(
    BoxOfficeAccess access,
    BoxOfficeView view,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CloseBoxOfficeCommand, BoxOfficeDto>
{
    public async Task<BoxOfficeDto> Handle(CloseBoxOfficeCommand command, CancellationToken cancellationToken)
    {
        var target = await access.ResolveAsync(command.Key, cancellationToken);
        if (target.Attendance?.OpenedAt is null)
            throw new ConflictException(ErrorCode.AttendanceNotOpened);
        if (target.Attendance.IsOpen)
        {
            target.Attendance.Close(clock.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return await view.BuildAsync(target, command.DeviceId, cancellationToken);
    }
}

// El enlace de la puerta: lo saca la cuenta del club (uno nuevo deja sin valor el anterior) para quien vaya a cobrar, que
// no necesita cuenta. Vale hasta el día siguiente al del partido.
internal sealed class CreateDoorLinkHandler(
    BoxOfficeAccess access,
    BoxOfficeView view,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CreateDoorLinkCommand, BoxOfficeDto>
{
    public async Task<BoxOfficeDto> Handle(CreateDoorLinkCommand command, CancellationToken cancellationToken)
    {
        var target = await access.ResolveAsync(new BoxOfficeKey.OfClub(command.MatchId), cancellationToken);
        var now = clock.GetUtcNow();
        if (target.Match.Status == MatchStatus.Cancelled || SpainTime.Today(now) > MatchAttendance.DoorLinkLastDay(target.Match.KickoffAt))
            throw new ConflictException(ErrorCode.AttendanceNotMatchDay);

        var attendance = target.Attendance;
        if (attendance is null)
        {
            attendance = target.Match.NewAttendance(target.Club.Id, target.TeamId, now);
            attendances.Add(attendance);
        }
        attendance.NewDoorToken(now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await view.BuildAsync(target with { Attendance = attendance }, null, cancellationToken);
    }
}

internal sealed class RemoveDoorLinkHandler(
    BoxOfficeAccess access,
    BoxOfficeView view,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RemoveDoorLinkCommand, BoxOfficeDto>
{
    public async Task<BoxOfficeDto> Handle(RemoveDoorLinkCommand command, CancellationToken cancellationToken)
    {
        var target = await access.ResolveAsync(new BoxOfficeKey.OfClub(command.MatchId), cancellationToken);
        if (target.Attendance?.DoorToken is not null)
        {
            target.Attendance.RemoveDoorToken(clock.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return await view.BuildAsync(target, null, cancellationToken);
    }
}
