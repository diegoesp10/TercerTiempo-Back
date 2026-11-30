using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Performances;

namespace TercerTiempo.Application.Squads.MatchSheet;

// El acta oficial cerrada lleva ya, de cada jugador, lo que el cuerpo técnico tendría que copiar a mano en el acta
// interna: si fue titular, sus minutos, sus goles y sus tarjetas. Aquí se traduce a los términos del acta interna, que es
// lo mismo que vuelca el vídeo cuando completa con el acta oficial:
//   - solo cuenta quien jugó (el suplente que no salió no tiene línea);
//   - los minutos van de 1 a 120 (quien entra en el descuento juega, aunque el acta le apunte 0);
//   - los goles de penalti son goles (el acta interna no los separa) y el gol en propia puerta no;
//   - con dos amarillas, la roja (el acta interna la exige).
internal static class OfficialSheetPrefill
{
    public static MatchSheetOfficialLineDto? From(OfficialSheetLine? line) =>
        line is not { Played: true }
            ? null
            : new MatchSheetOfficialLineDto(
                line.Started,
                Math.Clamp(line.MinutesPlayed, 1, PerformanceStats.MaxMinutes),
                line.Goals + line.PenaltyGoals,
                line.YellowCards,
                line.RedCard || line.YellowCards >= 2);

    // Los de nuestro lado que jugaron y no se han cruzado con ninguna ficha, por dorsal.
    public static IReadOnlyList<OfficialUnmatchedPlayerDto> Unmatched(IEnumerable<OfficialSheetLine> ourLines, IEnumerable<OfficialSheetLine> matched)
    {
        var taken = matched.Select(l => l.Id).ToHashSet();
        return ourLines
            .Where(l => l.Played && !taken.Contains(l.Id))
            .OrderBy(l => l.Started ? 0 : 1)
            .ThenBy(l => l.ShirtNumber ?? int.MaxValue)
            .ThenBy(l => l.FullName, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("es-ES"), ignoreCase: true))
            .Select(l => new OfficialUnmatchedPlayerDto(
                l.FullName,
                l.ShirtNumber,
                l.Started,
                Math.Clamp(l.MinutesPlayed, 1, PerformanceStats.MaxMinutes),
                l.Goals + l.PenaltyGoals))
            .ToList();
    }
}
