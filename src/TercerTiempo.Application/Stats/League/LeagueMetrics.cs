using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;

namespace TercerTiempo.Application.Stats.League;

// Unit: per90 (por cada 90 minutos), percent, rating o minutes. LowerIsBetter: los goles encajados.
internal sealed record LeagueMetric(string Key, string Label, string Unit, bool LowerIsBetter, Func<PlayerSeasonDetailTotals, double?> Value);

// Las cifras que dicen cómo juega cada puesto, las mismas para todos los de ese puesto en la liga. Los números por 90'
// solo tienen sentido con minutos: en la comparación entran los jugadores con 90' o más.
internal static class LeagueMetrics
{
    public const int MinMinutes = 90;

    // El acierto en el pase, con al menos estos pases intentados; los goles encajados, con al menos 90' en partidos en los
    // que se sabe cuántos encajó estando en el campo.
    private const int MinPassesForAccuracy = 10;

    private static readonly LeagueMetric Goals = Per90("goals", "Goles por 90'", t => t.Goals);
    private static readonly LeagueMetric Assists = Per90("assists", "Asistencias de gol por 90'", t => t.Assists);
    private static readonly LeagueMetric ShotsOnTarget = Per90("shotsOnTarget", "Tiros a puerta por 90'", t => t.ShotsOnTarget);
    private static readonly LeagueMetric KeyPasses = Per90("keyPasses", "Pases clave por 90'", t => t.KeyPasses);
    private static readonly LeagueMetric Tackles = Per90("tackles", "Entradas por 90'", t => t.Tackles);
    private static readonly LeagueMetric Interceptions = Per90("interceptions", "Intercepciones por 90'", t => t.Interceptions);
    private static readonly LeagueMetric Recoveries = Per90("recoveries", "Balones recuperados por 90'", t => t.Recoveries);
    private static readonly LeagueMetric Clearances = Per90("clearances", "Despejes por 90'", t => t.Clearances);
    private static readonly LeagueMetric Saves = Per90("saves", "Paradas por 90'", t => t.Saves);
    private static readonly LeagueMetric PassesCompleted = Per90("passesCompleted", "Pases completados por 90'", t => t.PassesCompleted);

    private static readonly LeagueMetric PassAccuracy = new("passAccuracy", "Acierto en el pase", "percent", false,
        t => t.PassesAttempted >= MinPassesForAccuracy ? Round(t.PassesCompleted * 100.0 / t.PassesAttempted) : null);

    private static readonly LeagueMetric Conceded = new("conceded", "Goles encajados por 90'", "per90", true,
        t => t.ConcededMinutes >= MinMinutes ? Round(t.GoalsConceded * 90.0 / t.ConcededMinutes) : null);

    private static readonly LeagueMetric Rating = new("rating", "Nota media", "rating", false, t => t.AverageRating is { } r ? Round(r) : null);
    private static readonly LeagueMetric Minutes = new("minutes", "Minutos jugados", "minutes", false, t => t.Minutes);

    // Las del puesto, la nota y los minutos; sin puesto, lo que sirve para cualquiera.
    public static IReadOnlyList<LeagueMetric> For(Position? position) => position switch
    {
        Position.Goalkeeper => [Saves, Conceded, PassAccuracy, Rating, Minutes],
        Position.Defender => [Clearances, Recoveries, Tackles, Interceptions, PassAccuracy, Goals, Rating, Minutes],
        Position.Midfielder => [PassesCompleted, PassAccuracy, KeyPasses, Assists, Recoveries, Goals, Rating, Minutes],
        Position.Forward => [Goals, ShotsOnTarget, Assists, KeyPasses, Recoveries, Rating, Minutes],
        _ => [Goals, Assists, KeyPasses, Recoveries, Rating, Minutes],
    };

    // Percentil del valor entre los de la población (que lo incluye si es de ella): la mitad de los empates cuenta como
    // por debajo. P75 = mejor que el 75 %. Con menos de dos valores no dice nada.
    public static double? Percentile(double? value, IReadOnlyCollection<double> population, bool lowerIsBetter)
    {
        if (value is not { } mine || population.Count < 2) return null;
        var worse = population.Count(v => lowerIsBetter ? v > mine + Tolerance : v < mine - Tolerance);
        var equal = population.Count(v => Math.Abs(v - mine) <= Tolerance);
        return Round((worse + 0.5 * equal) * 100.0 / population.Count);
    }

    // Puesto en la clasificación de la población: 1 + los que están mejor.
    public static int? Rank(double? value, IReadOnlyCollection<double> population, bool lowerIsBetter) =>
        value is { } mine && population.Count > 0
            ? 1 + population.Count(v => lowerIsBetter ? v < mine - Tolerance : v > mine + Tolerance)
            : null;

    private const double Tolerance = 0.0001;

    private static LeagueMetric Per90(string key, string label, Func<PlayerSeasonDetailTotals, int> count) =>
        new(key, label, "per90", false, t => t.Minutes > 0 ? Round(count(t) * 90.0 / t.Minutes) : null);

    private static double Round(double value) => Math.Round(value, 2);
}
