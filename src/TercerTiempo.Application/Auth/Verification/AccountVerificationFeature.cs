using System.ComponentModel;
using FluentValidation;
using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Email;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Auth.PasswordReset;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Players;
using static TercerTiempo.Application.Auth.AuthEmailLayout;

namespace TercerTiempo.Application.Auth.Verification;

// Verificar la cuenta: darse de alta no basta. Al terminar el alta llega al correo un enlace y, al aceptarlo, la cuenta
// (club, cuerpo técnico o jugador) queda verificada desde ese momento y su nombre sale con la insignia. Si no le llegó o
// caducó, pide otro desde su cuenta; el administrador también se lo puede reenviar a un club.
public static class AccountVerificationPolicy
{
    public const string Path = "/verificar-cuenta";

    public static readonly TimeSpan LinkLifetime = TimeSpan.FromDays(7);
}

public sealed record VerificationEmailDto(
    [property: Description("Correo al que se ha mandado el enlace.")]
    string Email);

public sealed record AccountVerifiedDto(
    AccountType Type,
    [property: Description("Nombre de la cuenta: el del club, el del técnico o el del jugador.")]
    string Name,
    [property: Description("Desde cuándo está verificada (si ya lo estaba, la fecha de entonces).")]
    DateTimeOffset VerifiedAt);

internal enum VerificationEmailResult
{
    Sent,
    AlreadyVerified,
    TooSoon,
    Unavailable,
    NoAccount,
}

// Manda el enlace a la cuenta, con el límite de envíos de cada una. No lanza por el correo: el alta no falla porque el
// envío no esté configurado o vaya lento (sale por detrás).
internal sealed class AccountVerificationSender(
    IIdentityService identity,
    IPlayerStore players,
    ICoachStore coaches,
    IClubStore clubs,
    IEmailOutbox outbox,
    VerificationLinkLimiter limiter,
    ILogger<AccountVerificationSender> logger)
{
    public async Task<(VerificationEmailResult Result, string? Email)> SendAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!outbox.Available) return (VerificationEmailResult.Unavailable, null);
        if (await VerifiedAtAsync(userId, cancellationToken) is not null) return (VerificationEmailResult.AlreadyVerified, null);

        var ticket = await identity.CreateVerificationLinkAsync(userId, cancellationToken);
        if (ticket is null) return (VerificationEmailResult.NoAccount, null);
        if (!limiter.TryAcquire(userId)) return (VerificationEmailResult.TooSoon, ticket.Email);

        var link = outbox.WebLink($"{AccountVerificationPolicy.Path}#{ticket.Token}");
        if (!outbox.Enqueue(AccountVerificationEmails.Link(ticket.Email, link, AccountVerificationPolicy.LinkLifetime)))
        {
            logger.LogError("No se ha podido encolar el correo para verificar la cuenta {UserId}", userId);
            return (VerificationEmailResult.Unavailable, ticket.Email);
        }

        logger.LogInformation("Correo para verificar la cuenta {UserId} encolado", userId);
        return (VerificationEmailResult.Sent, ticket.Email);
    }

    public async Task<DateTimeOffset?> VerifiedAtAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await players.GetByUserIdAsync(userId, cancellationToken) is { } player) return player.VerifiedAt;
        if (await coaches.GetByUserIdAsync(userId, cancellationToken) is { } coach) return coach.VerifiedAt;
        return (await clubs.GetByUserIdAsync(userId, cancellationToken))?.VerifiedAt;
    }

    // Lo que ve quien lo pide desde su cuenta (o el administrador): el porqué de que no salga.
    public static VerificationEmailDto ToDtoOrThrow((VerificationEmailResult Result, string? Email) sent) => sent.Result switch
    {
        VerificationEmailResult.Sent => new VerificationEmailDto(sent.Email!),
        VerificationEmailResult.AlreadyVerified => throw new ConflictException(ErrorCode.AuthAlreadyVerified),
        VerificationEmailResult.TooSoon => throw new ConflictException(ErrorCode.AuthVerificationTooSoon),
        VerificationEmailResult.Unavailable => throw new ServiceUnavailableException(ErrorCode.EmailUnavailable),
        _ => throw new NotFoundException(ErrorCode.AccountNotFound, ""),
    };
}

// «Mándame otra vez el correo»: desde la propia cuenta, mientras no esté verificada.
public sealed record ResendVerificationCommand : ICommand<VerificationEmailDto>;

internal sealed class ResendVerificationHandler(ICurrentUser currentUser, AccountVerificationSender sender)
    : ICommandHandler<ResendVerificationCommand, VerificationEmailDto>
{
    public async Task<VerificationEmailDto> Handle(ResendVerificationCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new UnauthenticatedException();
        return AccountVerificationSender.ToDtoOrThrow(await sender.SendAsync(userId, cancellationToken));
    }
}

// Abrir el enlace del correo: sin sesión (se abre desde el programa de correo, en cualquier navegador).
public sealed record VerifyAccountCommand(
    [property: Description("Lo que va detrás de # en el enlace del correo.")]
    string Token) : ICommand<AccountVerifiedDto>;

internal sealed class VerifyAccountValidator : AbstractValidator<VerifyAccountCommand>
{
    public VerifyAccountValidator() => RuleFor(x => x.Token).NotEmpty().MaximumLength(PasswordResetToken.MaxLength);
}

internal sealed class VerifyAccountHandler(
    IIdentityService identity,
    IPlayerStore players,
    ICoachStore coaches,
    IClubStore clubs,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<VerifyAccountHandler> logger) : ICommandHandler<VerifyAccountCommand, AccountVerifiedDto>
{
    public async Task<AccountVerifiedDto> Handle(VerifyAccountCommand command, CancellationToken cancellationToken)
    {
        var userId = await identity.ConfirmVerificationLinkAsync(command.Token, cancellationToken)
            ?? throw new ConflictException(ErrorCode.AuthVerificationLinkInvalid);
        var now = clock.GetUtcNow();

        AccountVerifiedDto verified;
        if (await players.GetByUserIdAsync(userId, cancellationToken) is { } player)
        {
            player.Verify(now);
            verified = new AccountVerifiedDto(AccountType.Player, player.DisplayName, player.VerifiedAt!.Value);
        }
        else if (await coaches.GetByUserIdAsync(userId, cancellationToken) is { } coach)
        {
            coach.Verify(now);
            verified = new AccountVerifiedDto(AccountType.Coach, coach.DisplayName, coach.VerifiedAt!.Value);
        }
        else if (await clubs.GetByUserIdAsync(userId, cancellationToken) is { } club)
        {
            club.Verify(now);
            verified = new AccountVerifiedDto(AccountType.Club, club.Name, club.VerifiedAt!.Value);
        }
        else
        {
            throw new ConflictException(ErrorCode.AuthVerificationLinkInvalid);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Cuenta {UserId} verificada con el enlace del correo", userId);
        return verified;
    }
}

internal static class AccountVerificationEmails
{
    public static EmailMessage Link(string to, string link, TimeSpan lifetime)
    {
        const string subject = "Verifica tu cuenta de Tercer Tiempo";
        var days = lifetime.TotalDays == 1 ? "1 día" : $"{lifetime.TotalDays:0} días";
        var why = "Te has dado de alta en Tercer Tiempo con este correo. Para que tu cuenta quede verificada, acepta este correo con el botón.";
        var badge = "En cuanto la verifiques, tu nombre saldrá en Tercer Tiempo con la insignia de verificado y desde cuándo lo está: así todos sabrán que eres tú y que estás dentro de la plataforma.";
        var valid = $"El enlace vale durante {days}. Si caduca, entra en tu cuenta y pide otro.";
        var notYou = "Si no te has dado de alta tú, no hagas nada: la cuenta no quedará verificada.";

        var text = Lines(
            "Hola:", "",
            why, "",
            "Para verificarla, abre este enlace:", link, "",
            badge, "",
            valid, "",
            notYou, "",
            "Tercer Tiempo");

        var html = Layout(subject,
            Paragraph("Hola:"),
            Paragraph(Escape(why)),
            $"""<p style="margin:24px 0">{Button(link, "Verificar mi cuenta")}</p>""",
            Paragraph(Escape(badge)),
            Paragraph(Escape(valid)),
            Paragraph(Escape(notYou)),
            $"""<p style="margin:24px 0 0;font-size:12px;color:#667085">Si el botón no funciona, copia esta dirección en el navegador:<br><span style="word-break:break-all">{Escape(link)}</span></p>""");

        return new EmailMessage(to, subject, text, html);
    }
}
