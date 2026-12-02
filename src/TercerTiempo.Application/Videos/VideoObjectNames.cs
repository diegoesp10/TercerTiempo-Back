using System.Globalization;
using System.Text;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Trainings;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Videos;

// Dónde va el archivo de un vídeo dentro del almacén, para que se pueda revisar a mano (panel de R2, un programa de S3 o la
// carpeta del servidor): clubs/<club>/ o, si el equipo no es de ningún club con cuenta, equipos/<equipo>/; y el nombre,
// fecha-local-vs-visitante[-1a-parte]. Sin nombres de personas: las claves salen en los registros y en el panel de R2.
internal static class VideoObjectNames
{
    private const int MaxSegment = 60;

    public static async Task<VideoObjectName> ForAsync(
        Guid teamId, Match match, VideoPart part, string extension, IClubStore clubs, ITeamStore teams, CancellationToken cancellationToken)
    {
        var names = (await teams.GetByIdsAsync([teamId, match.HomeTeamId, match.AwayTeamId], cancellationToken)).ToDictionary(t => t.Id, t => t.Name);
        var club = await clubs.GetByTeamAsync(teamId, cancellationToken);

        var folder = club is not null
            ? $"clubs/{Slug(club.Name, "club")}"
            : $"equipos/{Slug(names.GetValueOrDefault(teamId, ""), "equipo")}";
        return new VideoObjectName(folder, Stem(names.GetValueOrDefault(match.HomeTeamId, ""), names.GetValueOrDefault(match.AwayTeamId, ""), match.KickoffAt, part), extension);
    }

    public static string Stem(string home, string away, DateTimeOffset kickoffAt, VideoPart part)
    {
        var date = TimeZoneInfo.ConvertTime(kickoffAt, TrainingClock.Zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var half = part switch
        {
            VideoPart.FirstHalf => "-1a-parte",
            VideoPart.SecondHalf => "-2a-parte",
            _ => "",
        };
        return $"{date}-{Slug(home, "local")}-vs-{Slug(away, "visitante")}{half}";
    }

    // «C.D. Vallobín» → «cd-vallobin»: sin tildes, en minúsculas y solo letras, cifras y guiones.
    public static string Slug(string text, string fallback)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is '.' or '\'' or '’') continue;
            var lower = char.ToLowerInvariant(c);
            if (lower == 'ñ') lower = 'n';
            builder.Append(char.IsAsciiLetterOrDigit(lower) ? lower : '-');
        }

        var slug = string.Join('-', builder.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length > MaxSegment) slug = slug[..MaxSegment].TrimEnd('-');
        return slug.Length == 0 ? fallback : slug;
    }
}
