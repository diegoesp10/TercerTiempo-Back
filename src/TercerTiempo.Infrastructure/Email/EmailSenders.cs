using System.Security.Cryptography;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;
using TercerTiempo.Application.Abstractions.Email;

namespace TercerTiempo.Infrastructure.Email;

// Cómo sale un correo ya montado: a la carpeta (sin mandarlo) o por SMTP. Lo elige Email:Provider.
internal interface IEmailSender
{
    Task SendAsync(MimeMessage message, CancellationToken cancellationToken);
}

internal static class EmailComposer
{
    // ParseException con una dirección que no se puede usar (MimeKit admite algunas sin dominio: aquí no).
    public static MimeMessage Compose(EmailMessage email, EmailOptions options, DateTimeOffset now)
    {
        var to = MailboxAddress.Parse(email.To);
        if (string.IsNullOrEmpty(to.LocalPart) || string.IsNullOrEmpty(to.Domain))
            throw new ParseException("La dirección no tiene usuario y dominio", 0, 0);

        var from = new MailboxAddress(options.FromName, options.Sender);
        var message = new MimeMessage();
        message.From.Add(from);
        message.To.Add(to);
        foreach (var reply in email.ReplyTo ?? [])
            if (MailboxAddress.TryParse(reply, out var address) && !string.IsNullOrEmpty(address.Domain))
                message.ReplyTo.Add(address);
        message.Subject = email.Subject;
        message.Date = now;
        message.MessageId = MimeUtils.GenerateMessageId(from.Domain);
        // RFC 3834: un correo automático, para que los contestadores («estoy de vacaciones») no respondan.
        message.Headers.Add("Auto-Submitted", "auto-generated");
        message.Body = new BodyBuilder { TextBody = email.Text, HtmlBody = email.Html }.ToMessageBody();
        return message;
    }
}

// Desarrollo y datos falsos: cada correo, un .eml en la carpeta (se abre con cualquier programa de correo o con el Bloc
// de notas). Nunca sale del equipo.
internal sealed class FolderEmailSender(IOptions<EmailOptions> options, TimeProvider clock, ILogger<FolderEmailSender> logger) : IEmailSender
{
    public string Directory => Path.GetFullPath(options.Value.Folder);

    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var name = $"{clock.GetUtcNow():yyyyMMdd-HHmmss-fff}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}.eml";
        var path = Path.Combine(Directory, name);

        await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await message.WriteToAsync(file, cancellationToken);

        logger.LogInformation("Correo «{Subject}» guardado sin mandar en {Path}", message.Subject, path);
    }
}

// Publicación: por el servidor SMTP del proveedor, siempre cifrado (StartTls o SslOnConnect). Una conexión por correo:
// son pocos y así no queda ninguna abierta.
internal sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        var smtp = options.Value.Smtp;
        using var client = new SmtpClient { Timeout = (int)TimeSpan.FromSeconds(Math.Clamp(smtp.TimeoutSeconds, 5, 300)).TotalMilliseconds };

        await client.ConnectAsync(smtp.Host.Trim(), smtp.Port, smtp.Security, cancellationToken);
        if (!string.IsNullOrEmpty(smtp.UserName))
            await client.AuthenticateAsync(smtp.UserName, smtp.Password, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}
