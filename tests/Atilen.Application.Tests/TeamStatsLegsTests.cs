using Atilen.Application.Squads.TeamStats;
using Atilen.Domain.Matches;

namespace Atilen.Application.Tests;

public class TeamStatsLegsTests
{
    private static readonly Guid Season = Guid.NewGuid();
    private static readonly Guid Team = Guid.NewGuid();
    private static readonly Guid Rival = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();
    private static readonly DateTimeOffset Start = new(2026, 9, 6, 17, 0, 0, TimeSpan.Zero);

    private static Match Game(int matchday, Guid home, Guid away, int days) =>
        Match.Schedule(Season, matchday, home, away, Start.AddDays(days), null, null);

    [Fact]
    public void First_and_second_leg_follow_the_matchdays_even_when_played_in_another_order()
    {
        var second = Game(18, Team, Rival, 40);
        var first = Game(3, Rival, Team, 60);
        var other = Game(5, Other, Team, 20);

        var legs = GetSquadTeamStatsHandler.Legs([second, first, other], Team);

        Assert.Equal(1, legs[first.Id]);
        Assert.Equal(2, legs[second.Id]);
        Assert.Equal(1, legs[other.Id]);
    }

    [Fact]
    public void A_third_match_against_the_same_rival_is_neither_leg()
    {
        var first = Game(2, Team, Rival, 0);
        var second = Game(17, Rival, Team, 100);
        var cup = Game(30, Team, Rival, 150);

        var legs = GetSquadTeamStatsHandler.Legs([cup, second, first], Team);

        Assert.Equal(1, legs[first.Id]);
        Assert.Equal(2, legs[second.Id]);
        Assert.Null(legs[cup.Id]);
    }
}
