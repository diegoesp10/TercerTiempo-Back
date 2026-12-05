using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Atilen.Application.Abstractions.Email;

namespace Atilen.Infrastructure.Email;

// La prueba del administrador: el correo sale en el momento, por el mismo camino que los de la cola (servidor o carpeta,
// según Email), sin reintentos, y se sabe al instante qué ha pasado.
internal sealed class EmailDelivery(
    IOptions<EmailOptions> options,
    RoutingEmailSender sender,
    TimeProvider clock,
    ILogger<EmailDelivery> logger) : IEmailDelivery
{
    public EmailSetupDto Setup()
    {
        var settings = options.Value;
        var server = string.IsNullOrWhiteSpace(settings.Smtp.Host) ? null : $"{settings.Smtp.Host.Trim()}:{settings.Smtp.Port} ({settings.Smtp.Security})";
        var replyTo = string.IsNullOrWhiteSpace(settings.ReplyTo) ? null : settings.ReplyTo.Trim();
        return new EmailSetupDto(settings.Mode, settings.IsFolder ? null : server, settings.Sender, replyTo, settings.TestRecipients,
            settings.HasCredentials, settings.Problem());
    }

    public async Task<EmailDeliveryResult> SendNowAsync(EmailMessage email, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (settings.Problem() is { } problem)
            return new EmailDeliveryResult(EmailOutcome.Failed, $"El envío está sin configurar: {problem}.");

        MimeMessage message;
        try
        {
            message = EmailComposer.Compose(email, settings, clock.GetUtcNow());
        }
        catch (Exception error) when (error is ParseException or ArgumentException)
        {
            return new EmailDeliveryResult(EmailOutcome.Failed, "La dirección no se puede usar.");
        }

        try
        {
            var (route, why) = await sender.SendRoutedAsync(message, cancellationToken);
            logger.LogInformation("Correo de prueba «{Subject}» para {To}: {Route}", email.Subject, EmailMask.Mask(email.To), route);
            return route == EmailRoute.Server
                ? new EmailDeliveryResult(EmailOutcome.Sent, $"El servidor {settings.Smtp.Host.Trim()} lo ha aceptado: mira la bandeja de entrada (y el spam).")
                : new EmailDeliveryResult(EmailOutcome.Saved, $"Guardado como .eml en la carpeta de correos del servidor, sin mandar: {why}.");
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Correo de prueba «{Subject}» para {To} sin mandar ({Error})", email.Subject, EmailMask.Mask(email.To), EmailErrors.Describe(error));
            return new EmailDeliveryResult(EmailOutcome.Failed, $"No ha salido: {EmailErrors.Describe(error)}.");
        }
    }
}
