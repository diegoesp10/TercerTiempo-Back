using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using TercerTiempo.Application.Abstractions.Email;

namespace TercerTiempo.Infrastructure.Email;

// Manda los correos de la cola, de uno en uno. Un fallo pasajero (el servidor no responde, un 4xx) se reintenta a los 10 s,
// al minuto y a los 5 minutos; uno definitivo (dirección rechazada, usuario o contraseña del servidor mal) se descarta. El
// registro nunca guarda la dirección entera ni el contenido (los enlaces llevan el token).
internal sealed class EmailOutboxWorker(
    EmailOutbox outbox,
    IEmailSender sender,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    ILogger<EmailOutboxWorker> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogSetup();

        try
        {
            await foreach (var email in outbox.Reader.ReadAllAsync(stoppingToken))
                await DeliverAsync(email, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    internal async Task DeliverAsync(EmailMessage email, CancellationToken stoppingToken)
    {
        MimeMessage message;
        try
        {
            message = EmailComposer.Compose(email, options.Value, clock.GetUtcNow());
        }
        catch (Exception error) when (error is ParseException or ArgumentException)
        {
            logger.LogError("Correo «{Subject}» para {To} descartado: la dirección no se puede usar", email.Subject, EmailMask.Mask(email.To));
            return;
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await sender.SendAsync(message, stoppingToken);
                logger.LogInformation("Correo «{Subject}» para {To} entregado al envío", email.Subject, EmailMask.Mask(email.To));
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (attempt < RetryDelays.Length && IsTransient(error))
            {
                logger.LogWarning("Correo «{Subject}» para {To} sin mandar ({Error}); se reintenta en {Seconds} s",
                    email.Subject, EmailMask.Mask(email.To), Describe(error), RetryDelays[attempt].TotalSeconds);
                await Task.Delay(RetryDelays[attempt], clock, stoppingToken);
            }
            catch (Exception error)
            {
                logger.LogError("Correo «{Subject}» para {To} descartado sin mandar ({Error})", email.Subject, EmailMask.Mask(email.To), Describe(error));
                return;
            }
        }
    }

    // Lo definitivo no mejora reintentando: un 5xx del servidor (dirección o remitente rechazados), el usuario o la
    // contraseña del servidor, o un certificado que no vale.
    private static bool IsTransient(Exception error) => error switch
    {
        SmtpCommandException command => (int)command.StatusCode < 500,
        AuthenticationException or SslHandshakeException => false,
        _ => true,
    };

    // Sin el texto del servidor, que a veces repite la dirección del destinatario.
    private static string Describe(Exception error) => error switch
    {
        SmtpCommandException command => $"{command.ErrorCode}, {(int)command.StatusCode}",
        SmtpProtocolException => "el servidor ha respondido algo inesperado",
        AuthenticationException => "el servidor no acepta el usuario o la contraseña de Email:Smtp",
        SslHandshakeException => "no se ha podido cifrar la conexión con el servidor",
        _ => $"{error.GetType().Name}: {error.Message}",
    };

    private void LogSetup()
    {
        var settings = options.Value;
        if (outbox.Problem is { } problem)
            logger.LogWarning("Correo sin configurar ({Problem}): no sale ningún correo y «¿Has olvidado tu contraseña?» responde que ahora no se pueden mandar", problem);
        else if (sender is FolderEmailSender folder)
            logger.LogInformation("Correo de pruebas: no se manda ninguno, cada uno se guarda como .eml en {Folder}", folder.Directory);
        else
            logger.LogInformation("Correo por SMTP: {Host}:{Port} ({Security}) desde {From}", settings.Smtp.Host, settings.Smtp.Port, settings.Smtp.Security, settings.Sender);
    }
}

internal static class EmailMask
{
    // d***@ejemplo.com: lo justo para seguir un envío en el registro sin guardar la dirección.
    public static string Mask(string? email)
    {
        var at = email?.LastIndexOf('@') ?? -1;
        return at <= 0 ? "***" : $"{email![0]}***{email[at..]}";
    }
}
