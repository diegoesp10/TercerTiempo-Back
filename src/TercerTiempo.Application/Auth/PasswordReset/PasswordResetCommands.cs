using System.ComponentModel;
using FluentValidation;
using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Email;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Presence;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Auth.PasswordReset;

// «¿Has olvidado tu contraseña?»: el enlace para poner una nueva llega al correo de la cuenta. La respuesta es la misma
// exista o no la cuenta, y el correo sale por detrás: no se espera al servidor de correo, que delataría a las que existen.
public sealed record RequestPasswordResetCommand(
    [property: Description("Email con el que te diste de alta.")]
    string Email) : ICommand<bool>;

internal sealed class RequestPasswordResetValidator : AbstractValidator<RequestPasswordResetCommand>
{
    public RequestPasswordResetValidator() => RuleFor(x => x.Email).NotEmpty().MaximumLength(256).EmailAddress();
}

internal sealed class RequestPasswordResetHandler(
    IIdentityService identity,
    IEmailOutbox outbox,
    PasswordResetLimiter limiter,
    ILogger<RequestPasswordResetHandler> logger) : ICommandHandler<RequestPasswordResetCommand, bool>
{
    public async Task<bool> Handle(RequestPasswordResetCommand command, CancellationToken cancellationToken)
    {
        // Sin envío configurado no se finge que el correo va a llegar (vale igual para todas las cuentas: no dice nada de ninguna).
        if (!outbox.Available) throw new ServiceUnavailableException(ErrorCode.EmailUnavailable);

        var ticket = await identity.CreatePasswordResetAsync(command.Email.Trim(), cancellationToken);
        if (ticket is null)
        {
            logger.LogInformation("Enlace de contraseña nueva pedido para un email sin cuenta que pueda recuperarla: no se manda nada");
            return true;
        }

        if (!limiter.TryAcquire(ticket.UserId))
        {
            logger.LogWarning("Enlace de contraseña nueva de la cuenta {UserId} no mandado: ya lleva demasiados seguidos", ticket.UserId);
            return true;
        }

        var link = outbox.WebLink($"{PasswordResetEmails.ResetPath}#{ticket.Token}");
        if (!outbox.Enqueue(PasswordResetEmails.Link(ticket.Email, link, PasswordPolicy.ResetLinkLifetime)))
            logger.LogError("No se ha podido encolar el enlace de contraseña nueva de la cuenta {UserId}", ticket.UserId);
        return true;
    }
}

// Antes de pedir la contraseña nueva: si el enlace aún vale (sin gastarlo) y de qué cuenta es.
public sealed record VerifyPasswordResetQuery(
    [property: Description("Lo que va detrás de # en el enlace del correo.")]
    string Token) : IQuery<PasswordResetLinkDto>;

public sealed record PasswordResetLinkDto(
    [property: Description("Email de la cuenta: la página lo enseña y el gestor de contraseñas guarda con él la nueva.")]
    string Email);

// Las consultas no pasan por los validadores: un token vacío, demasiado largo o que no es de los nuestros es, sin más, un
// enlace que no vale.
internal sealed class VerifyPasswordResetHandler(IIdentityService identity) : IQueryHandler<VerifyPasswordResetQuery, PasswordResetLinkDto>
{
    public async Task<PasswordResetLinkDto> Handle(VerifyPasswordResetQuery query, CancellationToken cancellationToken) =>
        await identity.CheckPasswordResetAsync(query.Token, cancellationToken) is { } email
            ? new PasswordResetLinkDto(email)
            : throw new ConflictException(ErrorCode.AuthResetLinkInvalid);
}

public sealed record ResetPasswordCommand(
    [property: Description("Lo que va detrás de # en el enlace del correo.")]
    string Token,
    [property: Description("Contraseña nueva: al menos 10 caracteres con mayúscula, minúscula, número y símbolo (las mismas reglas que al darse de alta).")]
    string NewPassword,
    [property: Description("La contraseña nueva otra vez: tienen que coincidir.")]
    string ConfirmNewPassword) : ICommand<bool>;

internal sealed class ResetPasswordValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(PasswordResetToken.MaxLength);
        RuleFor(x => x.NewPassword).NotEmpty()
            .MinimumLength(PasswordPolicy.MinLength).WithCatalogMessage(ErrorCode.AuthPasswordTooShort, PasswordPolicy.MinLength)
            .MaximumLength(PasswordPolicy.MaxLength).WithCatalogMessage(ErrorCode.AuthPasswordTooLong, PasswordPolicy.MaxLength);
        RuleFor(x => x.ConfirmNewPassword).Equal(x => x.NewPassword).WithCatalogMessage(ErrorCode.AuthPasswordMismatch);
    }
}

// La contraseña nueva cierra todas las sesiones de la cuenta (también las que se renovaban solas en otros dispositivos)
// y no abre ninguna: se entra después con ella, como siempre. Al correo llega el aviso de que ha cambiado.
internal sealed class ResetPasswordHandler(
    IIdentityService identity,
    IAuthSessions sessions,
    PresenceBoard presence,
    IEmailOutbox outbox,
    TimeProvider clock,
    ILogger<ResetPasswordHandler> logger) : ICommandHandler<ResetPasswordCommand, bool>
{
    public async Task<bool> Handle(ResetPasswordCommand command, CancellationToken cancellationToken)
    {
        var done = await identity.ResetPasswordAsync(command.Token, command.NewPassword, cancellationToken);

        await sessions.CloseAllAsync(done.UserId, SessionsClosedBy.PasswordReset, cancellationToken);
        presence.EndUser(done.UserId);
        logger.LogInformation("Contraseña nueva puesta con el enlace del correo en la cuenta {UserId}: sesiones cerradas", done.UserId);

        outbox.Enqueue(PasswordResetEmails.Changed(done.Email, clock.GetUtcNow(), outbox.WebLink(PasswordResetEmails.ForgotPath), withLink: true));
        return true;
    }
}

// Lo que cabe en el enlace: la cuenta y el token de Identity en base64url (unos 250 caracteres); el tope corta a tiempo
// lo que no puede ser uno.
public static class PasswordResetToken
{
    public const int MaxLength = 1024;
}
