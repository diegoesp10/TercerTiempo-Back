using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace TercerTiempo.Application.Auth;

// Lo común de los correos de la cuenta (contraseña y verificación): el marco con la cabecera de Tercer Tiempo, los
// párrafos y el botón. El HTML lleva los estilos en línea, que es lo único que respetan todos los programas de correo.
internal static class AuthEmailLayout
{
    public static string Lines(params string[] lines) => string.Join("\n", lines);

    public static string Paragraph(string html) => $"""<p style="margin:0 0 16px">{html}</p>""";

    public static string Button(string link, string label) =>
        $"""<a href="{Escape(link)}" style="display:inline-block;background:#1a64d6;color:#ffffff;text-decoration:none;font-weight:600;padding:12px 20px;border-radius:8px">{Escape(label)}</a>""";

    public static string Layout(string title, params string[] body) => string.Join("\n",
        "<!DOCTYPE html>",
        """<html lang="es">""",
        $"""<head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>{Escape(title)}</title></head>""",
        """<body style="margin:0;padding:0;background:#f2f4f7">""",
        """<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f2f4f7;padding:24px 12px"><tr><td align="center">""",
        """<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background:#ffffff;border-radius:12px;overflow:hidden;font-family:Archivo,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#101828;font-size:15px;line-height:1.55">""",
        """<tr><td style="background:#10306f;padding:18px 24px;color:#ffffff;font-size:13px;font-weight:600;letter-spacing:.14em;text-transform:uppercase">Tercer Tiempo</td></tr>""",
        """<tr><td style="padding:28px 24px">""",
        string.Join("\n", body),
        "</td></tr>",
        """<tr><td style="padding:16px 24px;border-top:1px solid #eaecf0;font-size:12px;color:#667085">Este correo lo manda Tercer Tiempo automáticamente: no respondas a él.</td></tr>""",
        "</table>",
        "</td></tr></table>",
        "</body>",
        "</html>");

    // Solo lo que el HTML necesita escapar: las tildes, la ñ y las comillas latinas se quedan tal cual (el correo va en UTF-8).
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    public static string Escape(string value) => Html.Encode(value);
}
