using TercerTiempo.Domain.Common;

namespace TercerTiempo.Domain.Reschedules;

// El correo de la federación al que la app manda los cambios de horario acordados de las ligas de un ámbito (Asturias,
// Nacional...). Lo pone el administrador; sin correo, los clubes imprimen el acuerdo y lo presentan ellos.
public sealed class FederationContact : AggregateRoot
{
    public const int MaxEmailLength = MatchReschedule.MaxEmailLength;
    public const int MaxNameLength = 120;

    public Guid TerritoryId { get; private set; }

    // A quién va dirigido el correo («Comité de Competición de la RFFPA»); sin nombre, «la federación».
    public string? Name { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; private set; }

    private FederationContact() { }

    public static FederationContact Create(Guid territoryId, string email, string? name, DateTimeOffset now)
    {
        var contact = new FederationContact { Id = NewId(), TerritoryId = Guard.NotEmpty(territoryId, nameof(territoryId)) };
        contact.Update(email, name, now);
        return contact;
    }

    public void Update(string email, string? name, DateTimeOffset now)
    {
        Email = Guard.NotEmpty(email, "correo", MaxEmailLength);
        Name = string.IsNullOrWhiteSpace(name) ? null : Guard.NotEmpty(name, "nombre", MaxNameLength);
        UpdatedAt = now;
    }
}

public interface IFederationContactStore
{
    Task<FederationContact?> GetByTerritoryAsync(Guid territoryId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FederationContact>> GetAllAsync(CancellationToken cancellationToken = default);
    void Add(FederationContact contact);
    void Remove(FederationContact contact);
}
