using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Domain.Players;

public sealed class Player : AggregateRoot
{
    public Guid UserId { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public string NormalizedName { get; private set; } = string.Empty;
    public Position Position { get; private set; }
    public DateOnly? BirthDate { get; private set; }
    public DateTimeOffset RegisteredAt { get; private set; }
    public string? PhotoKey { get; private set; }

    // La cuenta está verificada: el jugador ha aceptado el correo que le llega al darse de alta (o el que pide después desde
    // su cuenta). Sale con una insignia junto a su nombre.
    public DateTimeOffset? VerifiedAt { get; private set; }
    public bool IsVerified => VerifiedAt is not null;

    // El jugador deja ver a cualquier cuenta con sesión su perfil completo (actas de Tercer Tiempo de su plantilla, nota,
    // asistencias...); sin esto, fuera de su club solo se ve la ficha básica con las actas oficiales.
    public bool PublicProfile { get; private set; }

    private Player() { }

    public static Player Register(Guid userId, string displayName, Position position, DateOnly? birthDate, DateTimeOffset now)
    {
        var name = Guard.NotEmpty(displayName, "nombre", 100);

        if (!Enum.IsDefined(position))
            throw new DomainException(ErrorCode.PlayerInvalidPosition);

        // Por ahora Tercer Tiempo es solo para equipos de categoría absoluta: todas las cuentas son de mayores de edad.
        if (birthDate is { } date && date > SpainTime.Today(now).AddYears(-18))
            throw new DomainException(ErrorCode.PlayerMinAge);

        var player = new Player
        {
            Id = NewId(),
            UserId = Guard.NotEmpty(userId, nameof(userId)),
            DisplayName = name,
            NormalizedName = NameNormalizer.Normalize(name),
            Position = position,
            BirthDate = birthDate,
            RegisteredAt = now,
        };

        player.RaiseDomainEvent(new PlayerRegisteredEvent(player.Id, now));
        return player;
    }

    public void SetPhoto(string photoKey) => PhotoKey = Guard.NotEmpty(photoKey, nameof(photoKey), 100);

    public void ClearPhoto() => PhotoKey = null;

    public void SetPublicProfile(bool isPublic) => PublicProfile = isPublic;

    // Volver a aceptar el correo no cambia la fecha: la insignia dice desde cuándo.
    public void Verify(DateTimeOffset now) => VerifiedAt ??= now;

    public void UpdateProfile(string displayName, Position position, DateOnly? birthDate)
    {
        var name = Guard.NotEmpty(displayName, "nombre", 100);

        if (!Enum.IsDefined(position))
            throw new DomainException(ErrorCode.PlayerInvalidPosition);

        DisplayName = name;
        NormalizedName = NameNormalizer.Normalize(name);
        Position = position;
        BirthDate = birthDate;
    }
}
