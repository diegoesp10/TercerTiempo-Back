using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Infrastructure.FootballData.FutbolAsturiano;

namespace TercerTiempo.Infrastructure.Identity;

internal sealed class IdentityService(
    UserManager<ApplicationUser> userManager,
    SessionStamps sessions,
    IOptions<AccountLockoutOptions> lockout,
    TimeProvider clock,
    ILogger<IdentityService> logger) : IIdentityService
{
    private static readonly TimeZoneInfo SiteZone = SiteClock.Resolve("Europe/Madrid");

    public async Task<Guid> CreateUserAsync(string email, string password, CancellationToken cancellationToken)
    {
        if (await userManager.FindByEmailAsync(email) is { } existing)
        {
            if (existing.ConfirmedAt is not null || await userManager.IsInRoleAsync(existing, AuthClaims.AdminRole))
                throw new ConflictException(ErrorCode.AuthEmailTaken);

            // Un alta anterior con este email se cortó a medias: se descarta para que la cuenta no se quede en el aire.
            var removed = await userManager.DeleteAsync(existing);
            if (!removed.Succeeded) throw new ConflictException(ErrorCode.AuthEmailTaken);
            logger.LogInformation("Descartada la cuenta sin confirmar {UserId} para volver a dar de alta su email", existing.Id);
        }

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
        };

        var result = await userManager.CreateAsync(user, password);
        if (!result.Succeeded) throw Failures(result, passwordField: "password");

        return user.Id;
    }

    // El usuario lo sigue el mismo AppDbContext de la petición que guarda el perfil (UserManager y la unidad de trabajo
    // comparten el contexto), así que la marca viaja en el SaveChanges del alta.
    public async Task ConfirmUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId);
        user.ConfirmedAt = clock.GetUtcNow();
    }

    // Borrado directo en la base: no pasa por el seguimiento de cambios, donde aún está el perfil que no se pudo guardar.
    public async Task DiscardUnconfirmedUserAsync(Guid userId)
    {
        try
        {
            await userManager.Users.Where(u => u.Id == userId && u.ConfirmedAt == null).ExecuteDeleteAsync();
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "No se ha podido borrar la cuenta sin confirmar {UserId}; la siguiente alta con su email la sustituirá", userId);
        }
    }

    public async Task<Guid?> ValidateCredentialsAsync(string email, string password, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null || user.ConfirmedAt is null) return null;

        // El administrador solo entra por /api/admin/login: su sesión nunca es la de una cuenta de club, técnico o jugador.
        if (await userManager.IsInRoleAsync(user, AuthClaims.AdminRole)) return null;

        if (await LockedMinutesAsync(user) is { } locked) throw new InvalidCredentialsException(ErrorCode.AuthLockedOut, locked);
        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await CountFailureAsync(user);
            if (await LockedMinutesAsync(user) is { } nowLocked) throw new InvalidCredentialsException(ErrorCode.AuthLockedOut, nowLocked);
            return null;
        }

        await userManager.ResetAccessFailedCountAsync(user);
        return user.Id;
    }

    public async Task<Guid?> ValidateAdminAsync(string userName, string password, bool secondFactorPending, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByNameAsync(userName);
        if (user is null || await LockedMinutesAsync(user) is not null) return null;

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await CountFailureAsync(user);
            return null;
        }

        if (!await userManager.IsInRoleAsync(user, AuthClaims.AdminRole)) return null;

        if (!secondFactorPending) await userManager.ResetAccessFailedCountAsync(user);
        return user.Id;
    }

    public async Task<string> GetSessionStampAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId);
        if (string.IsNullOrEmpty(user.SecurityStamp)) await userManager.UpdateSecurityStampAsync(user);
        return SessionStamps.Fingerprint(user.SecurityStamp);
    }

    public async Task<PasswordState> GetPasswordStateAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId);
        return new PasswordState(user.PasswordChangedAt, user.PasswordChangedAt + PasswordPolicy.ChangeInterval);
    }

    public async Task<string> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId);
        var now = clock.GetUtcNow();

        if (user.PasswordChangedAt + PasswordPolicy.ChangeInterval is { } next && next > now)
            throw new ConflictException(ErrorCode.AuthPasswordChangeTooSoon, LocalTime(next));

        // Con la cuenta bloqueada no se comprueba nada: un 409 y no un 401, que el frontal tomaría por sesión caducada.
        if (await LockedMinutesAsync(user) is { } locked) throw new ConflictException(ErrorCode.AuthLockedOut, locked);
        if (!await userManager.CheckPasswordAsync(user, currentPassword))
        {
            await CountFailureAsync(user);
            if (await LockedMinutesAsync(user) is { } nowLocked) throw new ConflictException(ErrorCode.AuthLockedOut, nowLocked);
            throw Invalid("currentPassword", ErrorCode.AuthCurrentPasswordWrong);
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
            throw Invalid("newPassword", ErrorCode.AuthPasswordSame);

        // ChangePasswordAsync guarda el usuario (con la contraseña nueva, la SecurityStamp nueva y la fecha del cambio)
        // solo si la contraseña cumple las reglas; si no, la fecha se deshace para que no la guarde otro SaveChanges.
        var previous = user.PasswordChangedAt;
        user.PasswordChangedAt = now;
        var result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            user.PasswordChangedAt = previous;
            throw Failures(result, passwordField: "newPassword");
        }

        await userManager.ResetAccessFailedCountAsync(user);
        sessions.Forget(user.Id);
        return user.Email!;
    }

    public async Task<PasswordResetTicket?> CreatePasswordResetAsync(string email, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null || !await CanUseEmailLinksAsync(user)) return null;

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        return new PasswordResetTicket(user.Id, user.Email!, PasswordResetTokens.Encode(user.Id, token));
    }

    public async Task<string?> CheckPasswordResetAsync(string token, CancellationToken cancellationToken)
    {
        if (await FindResetTargetAsync(token) is not { } target) return null;

        var valid = await userManager.VerifyUserTokenAsync(target.User, userManager.Options.Tokens.PasswordResetTokenProvider,
            UserManager<ApplicationUser>.ResetPasswordTokenPurpose, target.IdentityToken);
        return valid ? target.User.Email : null;
    }

    public async Task<PasswordResetDone> ResetPasswordAsync(string token, string newPassword, CancellationToken cancellationToken)
    {
        var (user, identityToken) = await FindResetTargetAsync(token) ?? throw new ConflictException(ErrorCode.AuthResetLinkInvalid);

        // ResetPasswordAsync comprueba el enlace antes que la contraseña y guarda el usuario (contraseña nueva, SecurityStamp
        // nueva, que gasta el enlace, y lo de aquí) solo si todo vale; si no, se deshace para que no lo guarde otro SaveChanges.
        // Quien recupera la contraseña por el correo vuelve a poder entrar aunque la cuenta estuviera bloqueada.
        var previous = (user.PasswordChangedAt, user.AccessFailedCount, user.LockoutEnd);
        user.PasswordChangedAt = clock.GetUtcNow();
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;

        var result = await userManager.ResetPasswordAsync(user, identityToken, newPassword);
        if (!result.Succeeded)
        {
            (user.PasswordChangedAt, user.AccessFailedCount, user.LockoutEnd) = previous;
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
                throw new ConflictException(ErrorCode.AuthResetLinkInvalid);
            throw Failures(result, passwordField: "newPassword");
        }

        sessions.Forget(user.Id);
        return new PasswordResetDone(user.Id, user.Email!);
    }

    public async Task<VerificationLinkTicket?> CreateVerificationLinkAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || !await CanUseEmailLinksAsync(user)) return null;

        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        return new VerificationLinkTicket(user.Id, user.Email!, PasswordResetTokens.Encode(user.Id, token));
    }

    // El usuario lo sigue el mismo AppDbContext que guarda la verificación del perfil: la marca viaja en ese SaveChanges.
    public async Task<Guid?> ConfirmVerificationLinkAsync(string token, CancellationToken cancellationToken)
    {
        if (!PasswordResetTokens.TryDecode(token, out var userId, out var identityToken)) return null;
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || !await CanUseEmailLinksAsync(user)) return null;

        var valid = await userManager.VerifyUserTokenAsync(user, userManager.Options.Tokens.EmailConfirmationTokenProvider,
            UserManager<ApplicationUser>.ConfirmEmailTokenPurpose, identityToken);
        if (!valid) return null;

        user.EmailConfirmed = true;
        return user.Id;
    }

    private sealed record ResetTarget(ApplicationUser User, string IdentityToken);

    // La cuenta del enlace, si aún puede recuperar la contraseña; el token de Identity se comprueba aparte.
    private async Task<ResetTarget?> FindResetTargetAsync(string token)
    {
        if (!PasswordResetTokens.TryDecode(token, out var userId, out var identityToken)) return null;
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user is not null && await CanUseEmailLinksAsync(user) ? new ResetTarget(user, identityToken) : null;
    }

    // Los enlaces del correo (contraseña nueva y verificación), solo para las cuentas con el alta terminada. El
    // administrador no: su contraseña sale de la configuración y entra con su propio segundo paso, que un correo no debe
    // poder saltarse.
    private async Task<bool> CanUseEmailLinksAsync(ApplicationUser user) =>
        user.ConfirmedAt is not null
        && !string.IsNullOrWhiteSpace(user.Email)
        && !await userManager.IsInRoleAsync(user, AuthClaims.AdminRole);

    private async Task<ApplicationUser> RequireAsync(Guid userId) =>
        await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthenticatedException();

    // Con el bloqueo apagado (desarrollo y datos falsos) los fallos ni se cuentan ni dejan a nadie fuera.
    private async Task<int?> LockedMinutesAsync(ApplicationUser user)
    {
        if (!lockout.Value.Enabled || !await userManager.IsLockedOutAsync(user)) return null;
        var end = await userManager.GetLockoutEndDateAsync(user) ?? clock.GetUtcNow();
        return Math.Max(1, (int)Math.Ceiling((end - clock.GetUtcNow()).TotalMinutes));
    }

    private async Task CountFailureAsync(ApplicationUser user)
    {
        if (lockout.Value.Enabled) await userManager.AccessFailedAsync(user);
    }

    private static string LocalTime(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, SiteZone).ToString("d 'de' MMMM 'a las' HH:mm", CultureInfo.GetCultureInfo("es-ES"));

    private static ValidationException Invalid(string field, string code) =>
        new([new ValidationFailure(field, ErrorCatalog.Format(code)) { ErrorCode = code, CustomState = Array.Empty<object>() }]);

    // Cada regla de Identity tiene su código en el catálogo (identity.PasswordTooShort...) para poder traducirla.
    private ValidationException Failures(IdentityResult result, string passwordField)
    {
        var failures = result.Errors.Select(e =>
        {
            var field = e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase) ? passwordField : "email";
            var code = "identity." + e.Code;
            object[] args = e.Code switch
            {
                "PasswordTooShort" => [userManager.Options.Password.RequiredLength],
                "PasswordRequiresUniqueChars" => [userManager.Options.Password.RequiredUniqueChars],
                "PasswordTooLong" => [PasswordPolicy.MaxLength],
                "PasswordRepeatedChars" => [PasswordPolicy.MaxRepeatedChars],
                _ => [],
            };
            return ErrorCatalog.Contains(code)
                ? new ValidationFailure(field, ErrorCatalog.Format(code, args)) { ErrorCode = code, CustomState = args }
                : new ValidationFailure(field, e.Description);
        });

        return new ValidationException(failures);
    }
}
