using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Domain.Attendance;

// La taquilla de un partido de uno de los equipos del club: cuánta gente vino y qué entradas se vendieron y a qué precio.
// Es solo del club: la apunta y la consulta su cuenta de club, nunca el cuerpo técnico, los jugadores ni el administrador.
// Una por club y partido; cada tipo de entrada (general, socios, invitaciones...) es una línea con su precio, así un cambio
// de precio no reescribe los partidos de antes.
public sealed class MatchAttendance : AggregateRoot
{
    public const int MaxSpectators = 100_000;
    public const int MaxTicketTypes = 10;
    public const int MaxTicketsPerType = 100_000;
    public const int MaxPriceCents = 100_000;
    public const int MaxTicketNameLength = 60;
    public const int MaxNotesLength = 500;

    private readonly List<MatchTicketSale> _tickets = [];

    public Guid ClubId { get; private set; }
    public Guid TeamId { get; private set; }
    public Guid MatchId { get; private set; }
    public int? Spectators { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<MatchTicketSale> Tickets => _tickets.AsReadOnly();

    public int TicketsSold => _tickets.Sum(t => t.Sold);

    public long RevenueCents => _tickets.Sum(t => t.AmountCents);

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

    // Se guarda entera cada vez, como el formulario: las líneas que ya no vienen se borran.
    public void Record(int? spectators, IReadOnlyList<TicketSaleDraft> tickets, string? notes, DateTimeOffset now)
    {
        if (tickets.Count > MaxTicketTypes)
            throw new DomainException(ErrorCode.CommonOutOfRange, "tipos de entrada", 0, MaxTicketTypes);

        var lines = tickets
            .Select((t, i) => MatchTicketSale.Create(Id, t.Name, t.PriceCents, t.Sold, i))
            .ToList();
        if (lines.GroupBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).Any(g => g.Count() > 1))
            throw new DomainException(ErrorCode.AttendanceDuplicateTicket);

        Spectators = spectators is { } count ? Guard.InRange(count, 0, MaxSpectators, "asistentes") : null;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : Guard.NotEmpty(notes, "notas", MaxNotesLength);
        _tickets.Clear();
        _tickets.AddRange(lines);
        UpdatedAt = now;
    }
}

public sealed record TicketSaleDraft(string Name, int PriceCents, int Sold);

public sealed class MatchTicketSale : Entity
{
    public Guid AttendanceId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int PriceCents { get; private set; }
    public int Sold { get; private set; }
    public int Order { get; private set; }

    public long AmountCents => (long)PriceCents * Sold;

    private MatchTicketSale() { }

    internal static MatchTicketSale Create(Guid attendanceId, string name, int priceCents, int sold, int order) =>
        new()
        {
            Id = NewId(),
            AttendanceId = attendanceId,
            Name = Guard.NotEmpty(name, "tipo de entrada", MatchAttendance.MaxTicketNameLength),
            PriceCents = Guard.InRange(priceCents, 0, MatchAttendance.MaxPriceCents, "precio de la entrada"),
            Sold = Guard.InRange(sold, 0, MatchAttendance.MaxTicketsPerType, "entradas vendidas"),
            Order = order,
        };
}

public interface IMatchAttendanceStore
{
    Task<MatchAttendance?> GetAsync(Guid clubId, Guid matchId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MatchAttendance>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default);
    void Add(MatchAttendance attendance);
    void Remove(MatchAttendance attendance);
}
