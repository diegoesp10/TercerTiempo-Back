using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Squads;

namespace TercerTiempo.Domain.Attendance;

// La taquilla de un partido en casa de uno de los equipos del club: cuánta gente entró, qué entradas se vendieron y a qué
// precio. Fuera no hay taquilla: lo que se cobra en un campo es del club que juega en casa. Es solo del club: la lleva su
// cuenta y, el día del partido, quien tenga el enlace de la puerta; nunca el cuerpo técnico, los jugadores ni el
// administrador. Una por club y partido; cada tipo de entrada (general, socios, niños...) es una línea con su precio. El
// partido es uno de liga (MatchId) o uno propio del club, creado desde la taquilla (OwnMatchId): siempre uno de los dos.
//
// Se apunta de dos maneras que se suman: a mano (las vendidas de cada tipo y las personas sin entrada) o en directo desde la
// puerta, un toque por persona (MatchAttendanceEntry), desde uno o varios móviles a la vez. Corregirla a mano deja las
// cifras tal como se escriben: los toques que llevaba pasan a formar parte de ellas.
public sealed class MatchAttendance : AggregateRoot
{
    public const int MaxPeople = 100_000;
    public const int MaxTicketTypes = 10;
    public const int MaxTicketsPerType = 100_000;
    public const int MaxPriceCents = 100_000;
    public const int MaxTicketNameLength = 60;
    public const int MaxNotesLength = 500;
    public const int DoorTokenLength = 24;

    // Un toque que llega con la taquilla ya cerrada (se quedó en la cola de un móvil sin cobertura) cuenta si se hizo antes
    // de cerrarla, con este margen por la hora del móvil, y si nadie la ha corregido a mano desde que se cerró.
    public static readonly TimeSpan LateEntryMargin = TimeSpan.FromMinutes(2);

    private readonly List<MatchTicketSale> _tickets = [];

    public Guid ClubId { get; private set; }
    public Guid TeamId { get; private set; }
    public Guid? MatchId { get; private set; }
    public Guid? OwnMatchId { get; private set; }
    public int FreeEntries { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset? OpenedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public DateTimeOffset? CorrectedAt { get; private set; }
    public string? DoorToken { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<MatchTicketSale> Tickets => _tickets.AsReadOnly();

    public bool IsOpen => OpenedAt is not null && ClosedAt is null;

    // Apuntada: se abrió en directo o se escribió a mano. Preparada (tipos, precios o el enlace) todavía no cuenta.
    public bool IsRecorded => OpenedAt is not null || CorrectedAt is not null;

    // El partido de la taquilla, sea de liga o propio (sus identificadores no se repiten entre las dos tablas).
    public Guid EventId => MatchId ?? OwnMatchId ?? Guid.Empty;

    private MatchAttendance() { }

    public static MatchAttendance Create(Guid clubId, Guid teamId, Guid matchId, DateTimeOffset now) =>
        new()
        {
            Id = NewId(),
            ClubId = Guard.NotEmpty(clubId, nameof(clubId)),
            TeamId = Guard.NotEmpty(teamId, nameof(teamId)),
            MatchId = Guard.NotEmpty(matchId, nameof(matchId)),
            CreatedAt = now,
            UpdatedAt = now,
        };

    public static MatchAttendance ForOwnMatch(Guid clubId, Guid teamId, Guid ownMatchId, DateTimeOffset now) =>
        new()
        {
            Id = NewId(),
            ClubId = Guard.NotEmpty(clubId, nameof(clubId)),
            TeamId = Guard.NotEmpty(teamId, nameof(teamId)),
            OwnMatchId = Guard.NotEmpty(ownMatchId, nameof(ownMatchId)),
            CreatedAt = now,
            UpdatedAt = now,
        };

    // La taquilla en directo se abre el día del partido (hora de España), y nunca la de uno aplazado o cancelado.
    public static bool OpensFor(Match match, DateTimeOffset now) => OpensFor(match.KickoffAt, match.Status, now);

    public static bool OpensFor(DateTimeOffset kickoffAt, MatchStatus status, DateTimeOffset now) =>
        status is not (MatchStatus.Postponed or MatchStatus.Cancelled) && SpainTime.Today(kickoffAt) == SpainTime.Today(now);

    // A mano se apunta desde el día del partido (la gente entra antes del saque), y nunca la de uno cancelado.
    public static bool RecordsFor(Match match, DateTimeOffset now) => RecordsFor(match.KickoffAt, match.Status, now);

    public static bool RecordsFor(DateTimeOffset kickoffAt, MatchStatus status, DateTimeOffset now) =>
        status != MatchStatus.Cancelled && SpainTime.Today(kickoffAt) <= SpainTime.Today(now);

    // El enlace de la puerta vale hasta que acaba el día siguiente al del partido, para cuadrar la caja con calma.
    public static DateOnly DoorLinkLastDay(Match match) => DoorLinkLastDay(match.KickoffAt);

    public static DateOnly DoorLinkLastDay(DateTimeOffset kickoffAt) => SpainTime.Today(kickoffAt).AddDays(1);

    // El partido propio pasa a otro equipo del club: su taquilla va con él. Abierta no se mueve.
    public void MoveTo(Guid teamId, DateTimeOffset now)
    {
        if (IsOpen) throw new DomainException(ErrorCode.AttendanceBoxOfficeOpen);
        if (teamId == TeamId) return;
        TeamId = Guard.NotEmpty(teamId, nameof(teamId));
        UpdatedAt = now;
    }

    // Los tipos de entrada con su precio: al prepararla, al abrirla o con ella abierta. Las vendidas no se tocan, y un tipo que
    // ya tiene entradas no se puede quitar (se corrige a mano al cerrarla).
    public void SetTicketTypes(IReadOnlyList<TicketTypeDraft> types, Func<Guid, int> liveEntriesOf, DateTimeOffset now)
    {
        var lines = Merge(types.Select(t => new TicketSaleDraft(t.Name, t.PriceCents, null, t.Id)).ToList());
        var removed = _tickets.Where(t => !lines.Contains(t)).FirstOrDefault(t => t.Sold + liveEntriesOf(t.Id) > 0);
        if (removed is not null)
            throw new DomainException(ErrorCode.AttendanceTicketInUse, removed.Name);

        _tickets.Clear();
        _tickets.AddRange(lines);
        UpdatedAt = now;
    }

    // Abrir la taquilla en directo, o volver a abrirla el mismo día si se cerró antes de tiempo.
    public void Open(DateTimeOffset now)
    {
        if (IsOpen) return;
        OpenedAt ??= now;
        ClosedAt = null;
        UpdatedAt = now;
    }

    // Cerrarla deja el partido apuntado con lo contado. Dos puertas que la cierran a la vez: la segunda no cambia nada.
    public void Close(DateTimeOffset now)
    {
        if (OpenedAt is null) throw new DomainException(ErrorCode.AttendanceNotOpened);
        if (!IsOpen) return;
        ClosedAt = now;
        UpdatedAt = now;
    }

    // Apuntarla o corregirla a mano: las cifras quedan como se escriben (con los toques de la puerta ya dentro, que quien
    // llama borra) y las líneas que no vienen se quitan. Con la taquilla abierta no se corrige: primero se cierra.
    public void Record(int freeEntries, IReadOnlyList<TicketSaleDraft> tickets, string? notes, DateTimeOffset now)
    {
        if (IsOpen) throw new DomainException(ErrorCode.AttendanceBoxOfficeOpen);

        var lines = Merge(tickets);
        var free = Guard.InRange(freeEntries, 0, MaxPeople, "personas sin entrada");
        if (free + lines.Sum(l => (long)l.Sold) > MaxPeople)
            throw new DomainException(ErrorCode.CommonOutOfRange, "asistentes", 0, MaxPeople);

        FreeEntries = free;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : Guard.NotEmpty(notes, "notas", MaxNotesLength);
        _tickets.Clear();
        _tickets.AddRange(lines);
        CorrectedAt = now;
        UpdatedAt = now;
    }

    // Si un toque que llega ahora cuenta: con la taquilla abierta, sí; cerrada, solo el que se hizo antes de cerrarla (se
    // quedó en la cola de un móvil sin cobertura) y si nadie la ha corregido a mano desde entonces.
    public bool TakesEntryMadeAt(DateTimeOffset madeAt) =>
        IsOpen || (OpenedAt is not null && ClosedAt is { } closed && (CorrectedAt is null || CorrectedAt < closed) && madeAt <= closed + LateEntryMargin);

    public MatchAttendanceEntry Enter(Guid entryId, Guid? ticketId, Guid deviceId, DateTimeOffset madeAt, DateTimeOffset now)
    {
        if (OpenedAt is null) throw new DomainException(ErrorCode.AttendanceNotOpened);
        if (!TakesEntryMadeAt(madeAt)) throw new DomainException(ErrorCode.AttendanceBoxOfficeClosed);
        if (ticketId is { } id && _tickets.All(t => t.Id != id)) throw new DomainException(ErrorCode.AttendanceUnknownTicket);
        return MatchAttendanceEntry.Create(entryId, Id, ticketId, deviceId, madeAt, now);
    }

    public void Undo(MatchAttendanceEntry entry, DateTimeOffset madeAt, DateTimeOffset now)
    {
        if (entry.AttendanceId != Id) throw new DomainException(ErrorCode.AttendanceUnknownEntry);
        if (entry.UndoneAt is not null) return;
        if (!TakesEntryMadeAt(madeAt)) throw new DomainException(ErrorCode.AttendanceBoxOfficeClosed);
        entry.Undo(now);
    }

    // Un enlace nuevo para la puerta (el anterior deja de valer).
    public string NewDoorToken(DateTimeOffset now)
    {
        DoorToken = InviteCodes.Generate(DoorTokenLength);
        UpdatedAt = now;
        return DoorToken;
    }

    public void RemoveDoorToken(DateTimeOffset now)
    {
        if (DoorToken is null) return;
        DoorToken = null;
        UpdatedAt = now;
    }

    // Las líneas que quedan: las que vienen con el identificador de una que ya estaba la conservan (sus toques siguen
    // apuntando a ella), el resto son nuevas; el orden es el que vienen. Sin nombres repetidos.
    private List<MatchTicketSale> Merge(IReadOnlyList<TicketSaleDraft> drafts)
    {
        if (drafts.Count > MaxTicketTypes)
            throw new DomainException(ErrorCode.CommonOutOfRange, "tipos de entrada", 0, MaxTicketTypes);

        var lines = new List<MatchTicketSale>();
        foreach (var (draft, order) in drafts.Select((d, i) => (d, i)))
        {
            var line = draft.Id is { } id ? _tickets.FirstOrDefault(t => t.Id == id && !lines.Contains(t)) : null;
            if (line is null)
                line = MatchTicketSale.Create(Id, draft.Name, draft.PriceCents, draft.Sold ?? 0, order);
            else
                line.Change(draft.Name, draft.PriceCents, draft.Sold ?? line.Sold, order);
            lines.Add(line);
        }
        if (lines.GroupBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).Any(g => g.Count() > 1))
            throw new DomainException(ErrorCode.AttendanceDuplicateTicket);
        return lines;
    }
}

// Un tipo de entrada al prepararla o con ella abierta: nombre y precio (las vendidas no se tocan).
public sealed record TicketTypeDraft(string Name, int PriceCents, Guid? Id = null);

// Una línea al apuntarla a mano: Sold null conserva las vendidas de la línea (solo con Id).
public sealed record TicketSaleDraft(string Name, int PriceCents, int? Sold, Guid? Id = null);

public sealed class MatchTicketSale : Entity
{
    public Guid AttendanceId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int PriceCents { get; private set; }
    // Las vendidas apuntadas a mano (o ya sumadas al corregirla); las de la puerta en directo se suman aparte.
    public int Sold { get; private set; }
    public int Order { get; private set; }

    private MatchTicketSale() { }

    internal static MatchTicketSale Create(Guid attendanceId, string name, int priceCents, int sold, int order)
    {
        var line = new MatchTicketSale { Id = NewId(), AttendanceId = attendanceId };
        line.Change(name, priceCents, sold, order);
        return line;
    }

    internal void Change(string name, int priceCents, int sold, int order)
    {
        Name = Guard.NotEmpty(name, "tipo de entrada", MatchAttendance.MaxTicketNameLength);
        PriceCents = Guard.InRange(priceCents, 0, MatchAttendance.MaxPriceCents, "precio de la entrada");
        Sold = Guard.InRange(sold, 0, MatchAttendance.MaxTicketsPerType, "entradas vendidas");
        Order = order;
    }
}

// Una persona que entra por la puerta con la taquilla en directo: con un tipo de entrada (TicketId) o sin entrada (null).
// El identificador lo pone el móvil que la apunta, así un reintento no la cuenta dos veces. Deshacerla la deja marcada
// (UndoneAt) en vez de borrarla, para que los otros móviles noten el cambio.
public sealed class MatchAttendanceEntry : Entity
{
    public Guid AttendanceId { get; private set; }
    public Guid? TicketId { get; private set; }
    public Guid DeviceId { get; private set; }
    // La hora del móvil al tocar; RecordedAt, la del servidor al recibirlo.
    public DateTimeOffset MadeAt { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }
    public DateTimeOffset? UndoneAt { get; private set; }

    private MatchAttendanceEntry() { }

    internal static MatchAttendanceEntry Create(Guid id, Guid attendanceId, Guid? ticketId, Guid deviceId, DateTimeOffset madeAt, DateTimeOffset now) =>
        new()
        {
            Id = Guard.NotEmpty(id, "toque"),
            AttendanceId = attendanceId,
            TicketId = ticketId,
            DeviceId = Guard.NotEmpty(deviceId, "móvil"),
            MadeAt = madeAt,
            RecordedAt = now,
        };

    internal void Undo(DateTimeOffset now) => UndoneAt ??= now;
}

// Lo que llevan los toques de la puerta de una taquilla (sin los deshechos): por tipo de entrada, sin entrada y, de ellos,
// los del móvil que pregunta.
public sealed record AttendanceEntryTotals(
    IReadOnlyDictionary<Guid, int> ByTicket,
    int Free,
    IReadOnlyDictionary<Guid, int> MineByTicket,
    int FreeMine,
    AttendanceEntryStamp Stamp)
{
    public static readonly AttendanceEntryTotals None =
        new(new Dictionary<Guid, int>(), 0, new Dictionary<Guid, int>(), 0, AttendanceEntryStamp.None);

    public int Of(Guid ticketId) => ByTicket.GetValueOrDefault(ticketId);

    public int MineOf(Guid ticketId) => MineByTicket.GetValueOrDefault(ticketId);
}

// Lo que cambia con cada toque o cada «Deshacer» de cualquier móvil (también los deshechos): para la huella de la taquilla.
public sealed record AttendanceEntryStamp(int Recorded, int Undone, DateTimeOffset? LastRecordedAt, DateTimeOffset? LastUndoneAt)
{
    public static readonly AttendanceEntryStamp None = new(0, 0, null, null);

    public static AttendanceEntryStamp Of(IReadOnlyCollection<MatchAttendanceEntry> entries) =>
        entries.Count == 0
            ? None
            : new(entries.Count, entries.Count(e => e.UndoneAt is not null), entries.Max(e => e.RecordedAt), entries.Max(e => e.UndoneAt));
}

public interface IMatchAttendanceStore
{
    // La del partido (de liga o propio) con ese identificador.
    Task<MatchAttendance?> GetAsync(Guid clubId, Guid eventId, CancellationToken cancellationToken = default);
    Task<MatchAttendance?> GetByDoorTokenAsync(string token, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchAttendance>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, AttendanceEntryTotals>> EntryTotalsAsync(
        IReadOnlyCollection<Guid> attendanceIds, Guid? deviceId, CancellationToken cancellationToken = default);
    Task<AttendanceEntryStamp> EntryStampAsync(Guid attendanceId, CancellationToken cancellationToken = default);
    // Cuántos móviles distintos del que pregunta han apuntado entradas desde esa hora (las otras puertas).
    Task<int> OtherDevicesSinceAsync(Guid attendanceId, Guid? deviceId, DateTimeOffset since, CancellationToken cancellationToken = default);
    // Los toques con esos identificadores, sean de la taquilla que sean (un reintento, o uno ajeno que no se toca).
    Task<IReadOnlyList<MatchAttendanceEntry>> GetEntriesAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchAttendanceEntry>> GetAllEntriesAsync(Guid attendanceId, CancellationToken cancellationToken = default);
    void Add(MatchAttendance attendance);
    void Remove(MatchAttendance attendance);
    void AddEntry(MatchAttendanceEntry entry);
    void RemoveEntries(IEnumerable<MatchAttendanceEntry> entries);
}
