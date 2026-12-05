using System.Text.Encodings.Web;
using System.Text.Unicode;
using Atilen.Application.Abstractions.Email;

namespace Atilen.Application.Common.Email;

// Qué cambia de un correo a otro dentro del mismo diseño: el título de la pestaña, el texto que los programas enseñan en
// la lista junto al asunto (preheader), la etiqueta pequeña sobre el título, el título y la línea del pie.
internal sealed record EmailPage(string Title, string Preheader, string Kicker, string Heading, string Footer);

internal enum NoteTone
{
    Info,
    Neutral,
    Warning,
}

// El diseño de todos los correos de Atilen: la cabecera azul del campo con el logotipo y el lema, una línea dorada, el
// contenido sobre blanco y el pie. HTML de correo: tablas y estilos en línea, que es lo único que respetan todos los
// programas (también Outlook, que no pinta degradados ni bordes redondeados y se queda con el color liso). Los colores
// son los de la web. Texto y HTML dicen siempre lo mismo.
internal static class EmailLayout
{
    // Dónde se pone el aviso de una copia (RescheduleEmails.Copy): al principio del contenido.
    public const string NoteSlot = "<!--aviso-->";

    private const string Font = "Archivo,'Segoe UI',Roboto,Helvetica,Arial,sans-serif";
    private const string Ink = "#101828";
    private const string Text = "#333d52";
    private const string Muted = "#5f6b80";
    private const string Line = "#e4e8ef";
    private const string Brand = "#1a64d6";
    private const string Action = "#1f6fe8";
    private const string Navy = "#0f2a6b";
    private const string Gold = "#d4a53a";
    private const string Canvas = "#eef1f6";

    public static string Lines(params string[] lines) => string.Join("\n", lines);

    public static string Paragraph(string html) => $"""<p style="margin:0 0 16px">{html}</p>""";

    // Botón «a prueba de balas»: una celda con el color de fondo y el enlace dentro, que se ve como botón también en
    // Outlook. En el móvil ocupa todo el ancho.
    public static string Button(string link, string label) =>
        $"""<table role="presentation" cellpadding="0" cellspacing="0" border="0" class="btn" style="margin:28px 0"><tr><td align="center" bgcolor="{Action}" style="border-radius:10px;background:{Action}"><a href="{Escape(link)}" target="_blank" style="display:inline-block;padding:14px 28px;font-family:{Font};font-size:16px;font-weight:700;line-height:1.2;color:#ffffff;text-decoration:none;border-radius:10px">{Escape(label)}</a></td></tr></table>""";

    // Un recuadro con borde de color a la izquierda: azul para lo que hay que saber, gris para lo secundario, ámbar para
    // un aviso de seguridad.
    public static string Note(string html, NoteTone tone = NoteTone.Info)
    {
        var (background, border) = tone switch
        {
            NoteTone.Warning => ("#fff6e5", "#f5b53f"),
            NoteTone.Neutral => ("#f4f6f9", "#b9c2d1"),
            _ => ("#eaf3fe", Brand),
        };
        return $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:0 0 16px"><tr><td style="background:{background};border-left:4px solid {border};border-radius:8px;padding:14px 16px;font-size:14px;line-height:1.55;color:#1f2838">{html}</td></tr></table>""";
    }

    public static string LinkFallback(string link) =>
        $"""<p style="margin:24px 0 0;padding-top:16px;border-top:1px solid {Line};font-size:12px;line-height:1.5;color:{Muted}">¿El botón no funciona? Copia esta dirección en el navegador:<br><a href="{Escape(link)}" target="_blank" style="color:{Brand};word-break:break-all">{Escape(link)}</a></p>""";

    // Los datos de un correo (el partido de un cambio de horario) en una ficha de dos columnas; la fila que importa, en azul.
    public static string Facts(IEnumerable<(string Label, string Value)> rows, string? highlight = null)
    {
        var cells = rows.Select((row, index) =>
        {
            var top = index == 0 ? "" : $"border-top:1px solid {Line};";
            var marked = row.Label == highlight;
            var background = marked ? "background:#eaf3fe;" : "";
            var value = marked ? "#10459a" : Ink;
            return $"""<tr><td style="{top}{background}padding:12px 16px;width:38%;vertical-align:top;font-size:13px;line-height:1.45;color:{Muted}">{Escape(row.Label)}</td><td style="{top}{background}padding:12px 16px;vertical-align:top;font-size:14px;line-height:1.45;font-weight:600;color:{value}">{Escape(row.Value)}</td></tr>""";
        });
        return $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:8px 0 20px;border:1px solid {Line};border-radius:12px;border-collapse:separate;overflow:hidden">{string.Concat(cells)}</table>""";
    }

    public static string Page(EmailPage page, params string[] body) => string.Join("\n",
        "<!DOCTYPE html>",
        """<html lang="es" xmlns="http://www.w3.org/1999/xhtml">""",
        "<head>",
        """<meta charset="utf-8">""",
        """<meta name="viewport" content="width=device-width, initial-scale=1">""",
        """<meta name="x-apple-disable-message-reformatting">""",
        """<meta name="color-scheme" content="light">""",
        """<meta name="supported-color-schemes" content="light">""",
        $"<title>{Escape(page.Title)}</title>",
        "<style>@media (max-width:620px){.px{padding-left:20px!important;padding-right:20px!important}.h1{font-size:22px!important}.btn{width:100%!important}.btn a{display:block!important}}</style>",
        "</head>",
        $"""<body style="margin:0;padding:0;background:{Canvas};-webkit-text-size-adjust:100%">""",
        // El texto de la lista de correos, oculto en el cuerpo; los espacios de relleno evitan que el programa lo complete
        // con lo que viene después.
        $"""<div style="display:none;max-height:0;overflow:hidden;opacity:0;mso-hide:all">{Escape(page.Preheader)}{string.Concat(Enumerable.Repeat("&#8199;&#65279;&#847; ", 40))}</div>""",
        $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="{Canvas}" style="background:{Canvas}"><tr><td align="center" style="padding:32px 12px">""",
        $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:600px;font-family:{Font}">""",
        $"""<tr><td class="px" bgcolor="{Navy}" style="background:{Navy};background-image:linear-gradient(135deg,#1d4fd8 0%,#0a1f5c 100%);border-radius:16px 16px 0 0;padding:22px 32px">""",
        """<table role="presentation" cellpadding="0" cellspacing="0" border="0"><tr>""",
        $"""<td style="vertical-align:middle;padding-right:14px"><img src="cid:{EmailBranding.LogoContentId}" width="48" height="48" alt="" style="display:block;border:0;outline:none;width:48px;height:48px"></td>""",
        $"""<td style="vertical-align:middle;font-family:{Font}"><div style="font-size:22px;line-height:1.1;font-weight:700;letter-spacing:.02em;color:#ffffff">Atilen</div><div style="margin-top:4px;font-size:12px;line-height:1.4;color:#c9d6f5">La gestión de tu club, del vestuario a la taquilla</div></td>""",
        "</tr></table>",
        "</td></tr>",
        $"""<tr><td bgcolor="{Gold}" style="height:4px;line-height:4px;font-size:0;background:{Gold}">&nbsp;</td></tr>""",
        $"""<tr><td class="px" bgcolor="#ffffff" style="background:#ffffff;border-radius:0 0 16px 16px;padding:36px 32px 32px;font-size:15px;line-height:1.6;color:{Text}">""",
        NoteSlot,
        $"""<p style="margin:0 0 8px;font-size:12px;line-height:1.4;font-weight:700;letter-spacing:.14em;text-transform:uppercase;color:{Brand}">{Escape(page.Kicker)}</p>""",
        $"""<h1 class="h1" style="margin:0 0 20px;font-size:26px;line-height:1.25;font-weight:700;color:{Ink}">{Escape(page.Heading)}</h1>""",
        string.Join("\n", body),
        "</td></tr>",
        $"""<tr><td class="px" align="center" style="padding:24px 32px 8px;font-size:12px;line-height:1.6;color:{Muted}">{Escape(page.Footer)}</td></tr>""",
        "</table>",
        "</td></tr></table>",
        "</body>",
        "</html>");

    // Solo lo que el HTML necesita escapar: las tildes, la ñ y las comillas latinas se quedan tal cual (el correo va en UTF-8).
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    public static string Escape(string value) => Html.Encode(value);
}
