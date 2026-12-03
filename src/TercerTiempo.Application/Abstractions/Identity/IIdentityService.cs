namespace TercerTiempo.Application.Abstractions.Identity;

// Cuándo se cambió la contraseña por última vez y desde cuándo se puede volver a cambiar (null: ya se puede).
public sealed record PasswordState(DateTimeOffset? ChangedAt, DateTimeOffset? NextChangeAt);

// El enlace para poner una contraseña nueva. Token: lo que va en el enlace, apto para una dirección web; lleva la cuenta y
// el token de Identity (firmado con las claves de Data Protection), que dura PasswordPolicy.ResetLinkLifetime y deja de
// valer en cuanto cambia la contraseña.
public sealed record PasswordResetTicket(Guid UserId, string Email, string Token);

// El enlace del correo para verificar la cuenta, hecho como el de la contraseña nueva (la cuenta y el token de Identity),
// que dura AccountVerificationPolicy.LinkLifetime y deja de valer si cambia la contraseña.
public sealed record VerificationLinkTicket(Guid UserId, string Email, string Token);

// La cuenta a la que se acaba de poner la contraseña nueva.
public sealed record PasswordResetDone(Guid UserId, string Email);

public interface IIdentityService
{
    // Crea la cuenta sin confirmar. El email solo está ocupado si es de una cuenta confirmada; la de un alta que se cortó
    // a medias se sustituye.
    Task<Guid> CreateUserAsync(string email, string password, CancellationToken cancellationToken);

    // Marca la cuenta como confirmada sin guardarla: se guarda en el mismo SaveChanges que su perfil, así que o quedan
    // las dos cosas o ninguna.
    Task ConfirmUserAsync(Guid userId, CancellationToken cancellationToken);

    // Borra la cuenta si sigue sin confirmar (el alta ha fallado después de crearla). Nunca lanza: si no se puede, la
    // cuenta sin confirmar no entra ni ocupa el email.
    Task DiscardUnconfirmedUserAsync(Guid userId);

    // Cada fallo cuenta para el bloqueo temporal; con la cuenta bloqueada lanza auth.locked_out.
    Task<Guid?> ValidateCredentialsAsync(string email, string password, CancellationToken cancellationToken);

    // Solo usuarios con el rol Admin; cada fallo cuenta para el bloqueo temporal de Identity. Con el segundo paso
    // pendiente (MFA), una contraseña buena no borra los fallos: así no se puede probar códigos sin fin.
    Task<Guid?> ValidateAdminAsync(string userName, string password, bool secondFactorPending, CancellationToken cancellationToken);

    // Huella de la sesión que viaja en el token: cambia con la contraseña y deja sin valor los tokens anteriores.
    Task<string> GetSessionStampAsync(Guid userId, CancellationToken cancellationToken);

    Task<PasswordState> GetPasswordStateAsync(Guid userId, CancellationToken cancellationToken);

    // Devuelve el email de la cuenta, para emitir el token de la sesión que hace el cambio.
    Task<string> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken);

    // null si con ese email no hay una cuenta que pueda recuperar la contraseña: no existe, el alta no terminó o es la del
    // administrador (su contraseña sale de la configuración).
    Task<PasswordResetTicket?> CreatePasswordResetAsync(string email, CancellationToken cancellationToken);

    // El email de la cuenta si el enlace aún vale, sin gastarlo; null si no.
    Task<string?> CheckPasswordResetAsync(string token, CancellationToken cancellationToken);

    // Pone la contraseña nueva con las mismas reglas que el alta. No se compara con la actual: quien tiene el enlace podría
    // ir probando contraseñas contra ella. El enlace queda gastado y la cuenta, desbloqueada. Sin límite de un cambio al
    // día (el enlace ya prueba que el correo es suyo), pero cuenta como cambio. ConflictException (auth.reset_link_invalid)
    // si el enlace ya no vale.
    Task<PasswordResetDone> ResetPasswordAsync(string token, string newPassword, CancellationToken cancellationToken);

    // null si la cuenta no puede verificarse: no existe, el alta no terminó, no tiene email o es la del administrador.
    Task<VerificationLinkTicket?> CreateVerificationLinkAsync(Guid userId, CancellationToken cancellationToken);

    // La cuenta del enlace si aún vale, con el email marcado como confirmado sin guardarlo (se guarda con la verificación de
    // su perfil, en el mismo SaveChanges); null si el enlace no vale. Se puede abrir más de una vez mientras no caduque.
    Task<Guid?> ConfirmVerificationLinkAsync(string token, CancellationToken cancellationToken);
}
