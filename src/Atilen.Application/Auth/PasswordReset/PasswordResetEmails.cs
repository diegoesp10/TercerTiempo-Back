using System.Globalization;
using Atilen.Application.Abstractions.Email;
using Atilen.Domain.Common;
using Atilen.Application.Common.Email;
using static Atilen.Application.Common.Email.EmailLayout;

namespace Atilen.Application.Auth.PasswordReset;

// Los dos correos de la contraseña: el enlace para poner una nueva y el aviso de que ha cambiado (con el enlace o desde
// la propia cuenta). Texto y HTML dicen lo mismo; el HTML, con el diseño de todos los correos (EmailLayout).
internal static class PasswordResetEmails
{
    public const string ResetPath = "/contrasena-nueva";
    public const string ForgotPath = "/recuperar-contrasena";

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    private const string AccountFooter = "Te escribimos porque esta dirección tiene una cuenta en Atilen.";

    public static EmailMessage Link(string to, string link, TimeSpan lifetime)
    {
        const string subject = "Pon una contraseña nueva en Atilen";
        var hours = Duration(lifetime);
        var asked = "Nos han pedido poner una contraseña nueva en la cuenta de Atilen de este correo.";
        var valid = $"El enlace vale durante {hours} y una sola vez. Al poner la contraseña nueva se cierran todas las sesiones abiertas con tu cuenta.";
        var notYou = "Si no lo has pedido tú, no hagas nada: tu contraseña sigue siendo la misma.";

        var text = Lines(
            "Hola:", "",
            asked, "",
            "Para ponerla, abre este enlace:", link, "",
            valid, "",
            notYou, "",
            "Atilen");

        var html = Page(new EmailPage(subject, valid, "Tu cuenta", "Pon una contraseña nueva", AccountFooter),
            Paragraph("Hola:"),
            Paragraph(Escape(asked)),
            Button(link, "Poner una contraseña nueva"),
            Note(Escape(valid)),
            Note(Escape(notYou), NoteTone.Neutral),
            LinkFallback(link));

        return new EmailMessage(to, subject, text, html);
    }

    public static EmailMessage Changed(string to, DateTimeOffset at, string forgotLink, bool withLink)
    {
        const string subject = "Tu contraseña de Atilen ha cambiado";
        var when = SpainTime.Local(at).ToString("d 'de' MMMM 'a las' HH:mm", Spanish);
        var how = withLink
            ? "con el enlace que te mandamos a este correo, y se han cerrado todas las sesiones que tenías abiertas"
            : "desde la propia cuenta, y se han cerrado las sesiones abiertas en otros dispositivos";
        var changed = $"La contraseña de tu cuenta de Atilen se ha cambiado el {when} (hora de España) {how}.";
        var you = "Si has sido tú, no tienes que hacer nada.";
        var notYou = withLink
            ? "Si no has sido tú, alguien ha podido entrar en tu correo: cambia la contraseña de tu correo y pon otra nueva en Atilen desde «¿Has olvidado tu contraseña?»."
            : "Si no has sido tú, pon otra nueva cuanto antes desde «¿Has olvidado tu contraseña?»: te mandaremos un enlace a este correo.";

        var text = Lines(
            "Hola:", "",
            changed, "",
            you, "",
            notYou, forgotLink, "",
            "Atilen");

        var html = Page(new EmailPage(subject, you, "Seguridad de tu cuenta", "Tu contraseña ha cambiado", AccountFooter),
            Paragraph("Hola:"),
            Paragraph(Escape(changed)),
            Note(Escape(you)),
            Note(Escape(notYou), NoteTone.Warning),
            Button(forgotLink, "Poner una contraseña nueva"));

        return new EmailMessage(to, subject, text, html);
    }

    private static string Duration(TimeSpan lifetime) =>
        lifetime == TimeSpan.FromHours(1) ? "1 hora"
        : lifetime.TotalMinutes % 60 == 0 ? $"{lifetime.TotalHours:0} horas"
        : $"{lifetime.TotalMinutes:0} minutos";
}
