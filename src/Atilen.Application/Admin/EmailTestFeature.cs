using System.ComponentModel;
using FluentValidation;
using Atilen.Application.Abstractions.Email;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Auth;
using Atilen.Application.Auth.PasswordReset;
using Atilen.Application.Auth.Verification;
using Atilen.Application.Reschedules;

namespace Atilen.Application.Admin;

// «Correo» en la administración: cómo está configurado el envío y una prueba que manda en el momento un ejemplo de cada
// correo de la app a la dirección que se elija, para saber si salen y cómo se ven. Los ejemplos llevan enlaces que no
// valen (no hay token detrás) y «Prueba ·» delante del asunto.
public sealed record GetEmailSetupQuery : IQuery<EmailSetupDto>;

public sealed record SendTestEmailsCommand(
    [property: Description("Dirección a la que mandar un ejemplo de cada correo. En pruebas solo sale si está en la lista (onlyTo); si no, se guarda en la carpeta.")]
    string To) : ICommand<EmailTestDto>;

public sealed record EmailTestResultDto(
    [property: Description("Qué correo de la app es.")]
    string Template,
    string Subject,
    [property: Description("Sent: el servidor lo ha aceptado; Saved: guardado en la carpeta sin mandar; Failed: no ha salido.")]
    EmailOutcome Outcome,
    [property: Description("Por qué, en una frase: el servidor que lo aceptó, por qué se quedó en la carpeta o qué falló.")]
    string Detail);

public sealed record EmailTestDto(string To, IReadOnlyList<EmailTestResultDto> Results);

internal sealed class GetEmailSetupHandler(IEmailDelivery delivery) : IQueryHandler<GetEmailSetupQuery, EmailSetupDto>
{
    public Task<EmailSetupDto> Handle(GetEmailSetupQuery query, CancellationToken cancellationToken) => Task.FromResult(delivery.Setup());
}

internal sealed class SendTestEmailsValidator : AbstractValidator<SendTestEmailsCommand>
{
    public SendTestEmailsValidator()
    {
        RuleFor(x => x.To).NotEmpty().MaximumLength(254).EmailAddress().WithMessage("Escribe una dirección de correo.");
    }
}

internal sealed class SendTestEmailsHandler(IEmailDelivery delivery, IEmailOutbox outbox, TimeProvider clock)
    : ICommandHandler<SendTestEmailsCommand, EmailTestDto>
{
    public async Task<EmailTestDto> Handle(SendTestEmailsCommand command, CancellationToken cancellationToken)
    {
        var to = command.To.Trim();
        var results = new List<EmailTestResultDto>();
        foreach (var (template, message) in EmailSamples.All(to, outbox.WebLink, clock.GetUtcNow()))
        {
            var result = await delivery.SendNowAsync(message, cancellationToken);
            results.Add(new EmailTestResultDto(template, message.Subject, result.Outcome, result.Detail));
        }
        return new EmailTestDto(to, results);
    }
}

// Un ejemplo de cada correo que manda la app, con los mismos textos y el mismo diseño que los de verdad.
internal static class EmailSamples
{
    public static IReadOnlyList<(string Template, EmailMessage Message)> All(string to, Func<string, string> link, DateTimeOffset now) =>
    [
        ("Verificar la cuenta", Sample(AccountVerificationEmails.Link(to, link($"{AccountVerificationPolicy.Path}#prueba"), AccountVerificationPolicy.LinkLifetime))),
        ("Contraseña nueva", Sample(PasswordResetEmails.Link(to, link($"{PasswordResetEmails.ResetPath}#prueba"), PasswordPolicy.ResetLinkLifetime))),
        ("Contraseña cambiada", Sample(PasswordResetEmails.Changed(to, now, link(PasswordResetEmails.ForgotPath), withLink: true))),
        ("Cambio de horario a la federación", Sample(RescheduleEmails.Sample(to, now))),
    ];

    private static EmailMessage Sample(EmailMessage message) => message with { Subject = "Prueba · " + message.Subject };
}
