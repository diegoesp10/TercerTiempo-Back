namespace TercerTiempo.Application.Abstractions.Identity;

// Lo que se entrega al navegador para renovar la sesión sin volver a entrar: viaja en una cookie que el código de la web
// no puede leer, nunca en el cuerpo de la respuesta. Persistent = «Mantener la sesión iniciada»: sin él, la cookie se
// borra al cerrar el navegador.
public sealed record RefreshCredential(string Token, DateTimeOffset ExpiresAt, bool Persistent);

public sealed record OpenedSession(Guid SessionId, RefreshCredential Refresh);

// Refresh null: el token ya se había cambiado hace un momento (dos pestañas a la vez o un reintento) y la cookie buena es
// la que se dio entonces; no se toca.
public sealed record RenewedSession(Guid UserId, string Email, Guid SessionId, RefreshCredential? Refresh);

// Por qué se cierran todas las sesiones de una cuenta: el cambio de contraseña desde la cuenta o la contraseña nueva
// puesta con el enlace del correo.
public enum SessionsClosedBy
{
    PasswordChange,
    PasswordReset,
}

// Sesiones de las cuentas (club, cuerpo técnico y jugador; el administrador no renueva: entra cada vez con su segundo
// paso). El token de acceso dura poco y la sesión se alarga con cada renovación hasta su tope.
public interface IAuthSessions
{
    Task<OpenedSession> OpenAsync(Guid userId, bool persistent, CancellationToken cancellationToken);

    // null si ya no vale: caducada, cerrada, desconocida, de antes de cambiar la contraseña o un token reutilizado (que
    // cierra la sesión entera).
    Task<RenewedSession?> RenewAsync(string refreshToken, CancellationToken cancellationToken);

    Task<bool?> IsPersistentAsync(Guid sessionId, CancellationToken cancellationToken);

    // «Salir»: por la cookie o, si no llega, por la sesión del token de acceso.
    Task CloseAsync(string? refreshToken, Guid? sessionId, CancellationToken cancellationToken);

    // Todas las de la cuenta (al cambiar la contraseña o al poner una nueva con el enlace del correo).
    Task CloseAllAsync(Guid userId, SessionsClosedBy reason, CancellationToken cancellationToken);
}
