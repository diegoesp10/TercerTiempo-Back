using System.Globalization;
using System.Text.RegularExpressions;

namespace TercerTiempo.Infrastructure.FootballData.FutbolAsturiano;

// WordPress marca en el body de cada página la entrada que muestra (`<body class="… postid-15383 …">`, también en los
// partidos ocultos por la API): así se sabe si la web ha devuelto la página pedida o ha llevado a otra.
internal static partial class WordPressPage
{
    public static bool IsPost(string html, int postId)
    {
        var body = BodyClasses().Match(html);
        if (!body.Success) return false;

        var wanted = "postid-" + postId.ToString(CultureInfo.InvariantCulture);
        return body.Groups["classes"].Value
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Contains(wanted, StringComparer.Ordinal);
    }

    [GeneratedRegex("""<body\b[^>]*?\bclass\s*=\s*(?<quote>["'])(?<classes>[^"']*)\k<quote>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BodyClasses();
}
