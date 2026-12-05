using System.Security.Cryptography;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;
using Atilen.Application.Abstractions.Email;

namespace Atilen.Infrastructure.Email;

// Cómo sale un correo ya montado: a la carpeta (sin mandarlo) o por SMTP. Lo elige RoutingEmailSender.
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
        // Sin otras respuestas (el acuerdo de un cambio de horario se contesta a los clubes), al soporte.
        if (message.ReplyTo.Count == 0 && MailboxAddress.TryParse(options.ReplyTo?.Trim() ?? "", out var support) && !string.IsNullOrEmpty(support.Domain))
            message.ReplyTo.Add(support);
        message.Subject = email.Subject;
        message.Date = now;
        message.MessageId = MimeUtils.GenerateMessageId(from.Domain);
        // RFC 3834: un correo automático, para que los contestadores («estoy de vacaciones») no respondan.
        message.Headers.Add("Auto-Submitted", "auto-generated");

        var body = new BodyBuilder { TextBody = email.Text, HtmlBody = email.Html };
        if (email.Html.Contains("cid:" + EmailBranding.LogoContentId, StringComparison.Ordinal))
        {
            var logo = body.LinkedResources.Add("atilen.png", EmailLogo.Png, new ContentType("image", "png"));
            logo.ContentId = EmailBranding.LogoContentId;
        }
        message.Body = body.ToMessageBody();
        return message;
    }
}

// El logotipo de la cabecera de los correos (112 × 112, se ve a 48): va dentro de cada correo, no enlazado a la web.
internal static class EmailLogo
{
    public static readonly byte[] Png = Load();

    private static byte[] Load()
    {
        using var stream = typeof(EmailLogo).Assembly.GetManifestResourceStream("Atilen.Infrastructure.Email.atilen-logo.png")
            ?? throw new InvalidOperationException("Falta el logotipo de los correos (Email/atilen-logo.png) en el ensamblado.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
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

// Por el servidor SMTP del proveedor, siempre cifrado (StartTls o SslOnConnect). Una conexión por correo:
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

// Elige por dónde sale cada correo según Email (RouteFor): por el servidor o a la carpeta. En publicación, todos por el
// servidor; en pruebas, solo los de la lista y con el usuario del servidor; con Provider folder, ninguno.
internal sealed class RoutingEmailSender(IOptions<EmailOptions> options, FolderEmailSender folder, SmtpEmailSender smtp) : IEmailSender
{
    public Task SendAsync(MimeMessage message, CancellationToken cancellationToken) => SendRoutedAsync(message, cancellationToken);

    public async Task<(EmailRoute Route, string? Why)> SendRoutedAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        var to = message.To.Mailboxes.FirstOrDefault()?.Address ?? "";
        var route = options.Value.RouteFor(to);
        if (route.Route == EmailRoute.Server) await smtp.SendAsync(message, cancellationToken);
        else await folder.SendAsync(message, cancellationToken);
        return route;
    }
}
