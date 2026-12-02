using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TercerTiempo.Infrastructure.Identity;

// Una sesión iniciada en un navegador. La renueva un token largo de un solo uso que viaja en una cookie que el código de
// la web no puede leer; aquí solo se guarda su huella (SHA-256), nunca el token. Cada renovación lo cambia (rotación) y
// el anterior se sigue aceptando unos segundos, por si dos pestañas renuevan a la vez; usar uno ya cambiado pasado ese
// margen es señal de que alguien lo ha copiado y cierra la sesión entera.
public sealed class AuthSession
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public string? PreviousTokenHash { get; private set; }
    public DateTimeOffset? RotatedAt { get; private set; }

    // Huella de la contraseña con la que se abrió (la misma que el claim sst): si cambia, la sesión ya no se renueva.
    public string SessionStamp { get; private set; } = string.Empty;

    // «Mantener la sesión iniciada».
    public bool Persistent { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastUsedAt { get; private set; }

    // Hasta cuándo se puede renovar si no se usa (se alarga con cada renovación, nunca más allá de AbsoluteExpiresAt).
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset AbsoluteExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? RevokedReason { get; private set; }

    private AuthSession() { }

    public static AuthSession Open(Guid userId, string tokenHash, string stamp, bool persistent, DateTimeOffset now, TimeSpan idle, TimeSpan max)
    {
        var absolute = now + max;
        return new AuthSession
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = tokenHash,
            SessionStamp = stamp,
            Persistent = persistent,
            CreatedAt = now,
            LastUsedAt = now,
            ExpiresAt = Min(now + idle, absolute),
            AbsoluteExpiresAt = absolute,
        };
    }

    public bool IsOpen(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}

// Por qué se cerró una sesión (para el administrador y los registros; no se enseña a nadie).
internal static class AuthSessionClosed
{
    public const string Logout = "logout";
    public const string PasswordChanged = "password";
    public const string PasswordReset = "password-reset";
    public const string Reused = "reused";
    public const string TooMany = "too-many";
    public const string NoAccount = "no-account";
}

internal sealed class AuthSessionConfiguration : IEntityTypeConfiguration<AuthSession>
{
    public void Configure(EntityTypeBuilder<AuthSession> builder)
    {
        builder.ToTable("AuthSessions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.TokenHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(s => s.PreviousTokenHash).HasMaxLength(64).IsUnicode(false);
        builder.Property(s => s.SessionStamp).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(s => s.RevokedReason).HasMaxLength(20).IsUnicode(false);
        builder.HasIndex(s => s.TokenHash).IsUnique();
        builder.HasIndex(s => s.PreviousTokenHash);
        builder.HasIndex(s => new { s.UserId, s.ExpiresAt });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
