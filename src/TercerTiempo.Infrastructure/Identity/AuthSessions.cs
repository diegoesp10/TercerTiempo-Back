using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Infrastructure.Persistence;

namespace TercerTiempo.Infrastructure.Identity;

internal sealed class AuthSessions(
    AppDbContext db,
    IOptions<JwtOptions> options,
    TimeProvider clock,
    ILogger<AuthSessions> logger) : IAuthSessions
{
    // Lo cerrado o caducado se guarda unos días (para ver qué pasó con una sesión) y luego se borra al abrir otra.
    private static readonly TimeSpan KeepClosed = TimeSpan.FromDays(7);

    public async Task<OpenedSession> OpenAsync(Guid userId, bool persistent, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow();

        var securityStamp = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.SecurityStamp)
            .FirstOrDefaultAsync(cancellationToken);

        var forgotten = now - KeepClosed;
        await db.Set<AuthSession>()
            .Where(s => s.UserId == userId && (s.ExpiresAt < forgotten || s.RevokedAt < forgotten))
            .ExecuteDeleteAsync(cancellationToken);

        // Al pasar del tope de sesiones abiertas se cierran las que llevan más tiempo sin usarse.
        var open = await db.Set<AuthSession>()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderBy(s => s.LastUsedAt)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);
        var surplus = open.Count - Math.Max(1, settings.MaxSessionsPerUser) + 1;
        if (surplus > 0)
        {
            var oldest = open.Take(surplus).ToList();
            await Revoke(db.Set<AuthSession>().Where(s => oldest.Contains(s.Id)), AuthSessionClosed.TooMany, now, cancellationToken);
        }

        var token = NewToken();
        var session = AuthSession.Open(userId, Hash(token), SessionStamps.Fingerprint(securityStamp), persistent, now, Idle(persistent), MaxAge);
        db.Set<AuthSession>().Add(session);
        await db.SaveChangesAsync(cancellationToken);

        return new OpenedSession(session.Id, new RefreshCredential(token, session.ExpiresAt, persistent));
    }

    public async Task<RenewedSession?> RenewAsync(string token, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var hash = Hash(token);

        var current = await db.Set<AuthSession>().AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == hash, cancellationToken);
        if (current is not null)
        {
            if (!current.IsOpen(now)) return null;
            var email = await CheckAccountAsync(current, now, cancellationToken);
            if (email is null) return null;

            var next = NewToken();
            var expires = AuthSession.Min(now + Idle(current.Persistent), current.AbsoluteExpiresAt);
            var nextHash = Hash(next);

            // Solo cambia el token quien llega primero: si otra pestaña lo ha cambiado justo ahora, esta entra por el margen.
            var rotated = await db.Set<AuthSession>()
                .Where(s => s.Id == current.Id && s.TokenHash == hash && s.RevokedAt == null)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.TokenHash, nextHash)
                    .SetProperty(s => s.PreviousTokenHash, hash)
                    .SetProperty(s => s.RotatedAt, now)
                    .SetProperty(s => s.LastUsedAt, now)
                    .SetProperty(s => s.ExpiresAt, expires), cancellationToken);

            if (rotated == 1)
                return new RenewedSession(current.UserId, email, current.Id, new RefreshCredential(next, expires, current.Persistent));
        }

        var previous = await db.Set<AuthSession>().AsNoTracking().FirstOrDefaultAsync(s => s.PreviousTokenHash == hash, cancellationToken);
        if (previous is null || !previous.IsOpen(now)) return null;

        // El token anterior dentro del margen: dos pestañas renovando a la vez o un reintento. Vale, pero la cookie no se
        // toca (el navegador ya tiene la nueva).
        if (previous.RotatedAt is { } rotatedAt && now - rotatedAt <= TimeSpan.FromSeconds(Math.Max(0, options.Value.RefreshGraceSeconds)))
        {
            var email = await CheckAccountAsync(previous, now, cancellationToken);
            return email is null ? null : new RenewedSession(previous.UserId, email, previous.Id, null);
        }

        // Un token ya cambiado que vuelve pasado el margen: alguien tiene una copia. Se cierra la sesión entera.
        logger.LogWarning("Token de renovación reutilizado fuera de plazo: sesión {SessionId} de {UserId} cerrada.", previous.Id, previous.UserId);
        await Revoke(db.Set<AuthSession>().Where(s => s.Id == previous.Id), AuthSessionClosed.Reused, now, cancellationToken);
        return null;
    }

    public async Task<bool?> IsPersistentAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var persistent = await db.Set<AuthSession>().AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => (bool?)s.Persistent)
            .FirstOrDefaultAsync(cancellationToken);
        return persistent;
    }

    public async Task CloseAsync(string? token, Guid? sessionId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(token))
        {
            var hash = Hash(token);
            await Revoke(db.Set<AuthSession>().Where(s => s.TokenHash == hash || s.PreviousTokenHash == hash), AuthSessionClosed.Logout, now, cancellationToken);
        }
        if (sessionId is { } id)
            await Revoke(db.Set<AuthSession>().Where(s => s.Id == id), AuthSessionClosed.Logout, now, cancellationToken);
    }

    public Task CloseAllAsync(Guid userId, SessionsClosedBy reason, CancellationToken cancellationToken) =>
        Revoke(db.Set<AuthSession>().Where(s => s.UserId == userId),
            reason == SessionsClosedBy.PasswordReset ? AuthSessionClosed.PasswordReset : AuthSessionClosed.PasswordChanged,
            clock.GetUtcNow(), cancellationToken);

    // La sesión solo se renueva si la cuenta sigue existiendo con la misma contraseña con la que se abrió.
    private async Task<string?> CheckAccountAsync(AuthSession session, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == session.UserId)
            .Select(u => new { u.Email, u.SecurityStamp })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null || string.IsNullOrEmpty(user.Email))
        {
            await Revoke(db.Set<AuthSession>().Where(s => s.Id == session.Id), AuthSessionClosed.NoAccount, now, cancellationToken);
            return null;
        }
        if (SessionStamps.Fingerprint(user.SecurityStamp) != session.SessionStamp)
        {
            await Revoke(db.Set<AuthSession>().Where(s => s.Id == session.Id), AuthSessionClosed.PasswordChanged, now, cancellationToken);
            return null;
        }
        return user.Email;
    }

    private static Task<int> Revoke(IQueryable<AuthSession> sessions, string reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        sessions.Where(s => s.RevokedAt == null).ExecuteUpdateAsync(set => set
            .SetProperty(s => s.RevokedAt, now)
            .SetProperty(s => s.RevokedReason, reason), cancellationToken);

    private TimeSpan Idle(bool persistent) => persistent
        ? TimeSpan.FromDays(Math.Max(1, options.Value.RefreshDays))
        : TimeSpan.FromHours(Math.Max(1, options.Value.SessionHours));

    private TimeSpan MaxAge => TimeSpan.FromDays(Math.Max(1, options.Value.RefreshMaxDays));

    // 256 bits al azar en base64url: no se puede adivinar y se guarda solo su huella.
    private static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
