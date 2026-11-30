using System.Reflection;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Stats.League;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Tests;

// El jugador frente a los de su puesto en la liga: cuentan su plantilla y las abiertas a solicitudes, con 90' o más; uno
// a uno solo sus compañeros y, de fuera, quien ha hecho público su perfil.
public class LeagueComparisonTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly Team _home = Team.Create("CD Vallobín", "VAL", null);
    private readonly Team _rival = Team.Create("Atlético Lugones", "LUG", null);
    private readonly Competition _competition = Competition.Create("1ª AsturFútbol", "Primera", CompetitionLevel.Regional, 5, null, "Asturias", null);
    private readonly Guid _coachId = Guid.NewGuid();
    private readonly Squad _mine;
    private readonly Squad _open;
    private readonly List<Player> _accounts = [];
    private readonly List<PlayerSeasonDetailTotals> _totals = [];
    private readonly SquadPlayer _pelayo;

    public LeagueComparisonTests()
    {
        var season = _competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
        _mine = Squad.Create(_home.Id, season.Id, _coachId, Now);
        _open = Squad.Create(_rival.Id, season.Id, Guid.NewGuid(), Now);
        _open.SetVisibility(SquadVisibility.Public);

        _pelayo = Add(_mine, "Pelayo Fernández", Position.Defender, minutes: 180, clearances: 4);
        Add(_mine, "Nel Suárez", Position.Defender, minutes: 90, clearances: 0);
        Add(_mine, "Xuan Menéndez", Position.Forward, minutes: 270, clearances: 0, goals: 3);
        var gone = Add(_mine, "Toni Iglesias", Position.Defender, minutes: 90, clearances: 1);
        _mine.RemovePlayer(gone.Id, Now);

        Add(_open, "Rubén Álvarez", Position.Defender, minutes: 90, clearances: 3, publicProfile: true);
        Add(_open, "Iyán García", Position.Defender, minutes: 90, clearances: 1, publicProfile: false);
        Add(_open, "Sergio Rodríguez", Position.Defender, minutes: 180, clearances: 2);
        Add(_open, "Dani López", Position.Defender, minutes: 45, clearances: 5, publicProfile: true);
    }

    [Fact]
    public async Task A_player_is_ranked_among_the_players_of_his_position_with_enough_minutes()
    {
        var result = await Handler(Coach(_coachId)).Handle(new GetLeagueComparisonQuery(_mine.Id, _pelayo.Id), default);

        Assert.Equal((Position.Defender, Position.Defender), (result.Position, result.ComparedAs));
        Assert.Equal((180, 90), (result.Minutes, result.MinMinutes));
        // Pelayo, Nel y Toni (aunque se fue, jugó) de su plantilla; Rubén, Iyán y Sergio de la abierta. Ni Xuan (delantero)
        // ni Dani (45').
        Assert.Equal((6, 2), (result.PlayersCompared, result.SquadsCompared));

        // Despejes por 90': Pelayo 2; Nel 0, Toni 1, Rubén 3, Iyán 1, Sergio 1.
        var clearances = result.Metrics.Single(m => m.Key == "clearances");
        Assert.Equal(2.0, clearances.Value);
        Assert.Equal(Math.Round(8.0 / 6, 2), clearances.Average);
        Assert.Equal(3.0, clearances.Best);
        Assert.Equal((2, 6), (clearances.Rank, clearances.Ranked));
        Assert.Equal(Math.Round(4.5 * 100 / 6, 2), clearances.Percentile);
        Assert.Contains(result.Metrics, m => m.Key == "passAccuracy");
        Assert.DoesNotContain(result.Metrics, m => m.Key == "saves");
    }

    [Fact]
    public async Task One_to_one_only_teammates_and_outsiders_who_made_their_profile_public()
    {
        var result = await Handler(Coach(_coachId)).Handle(new GetLeagueComparisonQuery(_mine.Id, _pelayo.Id), default);

        // Nel, compañero; Rubén, de la plantilla abierta y con el perfil público. Iyán y Sergio cuentan en la media pero no
        // salen; Toni se ha ido; Dani no llega a los minutos; Xuan es de otro puesto.
        Assert.Equal(["Nel Suárez", "Rubén Álvarez"], result.Peers.Select(p => p.Name));
        Assert.Equal([true, false], result.Peers.Select(p => p.SameSquad));
        var ruben = result.Peers.Single(p => p.Name == "Rubén Álvarez");
        Assert.Equal(("Atlético Lugones", 3.0), (ruben.TeamName, ruben.Values.Single(v => v.Key == "clearances").Value));
    }

    [Fact]
    public async Task A_squad_that_is_no_longer_open_does_not_show_anyone_even_with_a_public_profile()
    {
        _open.SetVisibility(SquadVisibility.Private);

        var result = await Handler(Coach(_coachId)).Handle(new GetLeagueComparisonQuery(_mine.Id, _pelayo.Id), default);

        Assert.DoesNotContain(result.Peers, p => !p.SameSquad);
    }

    [Fact]
    public async Task He_can_be_compared_with_another_position_and_still_gets_his_place()
    {
        var result = await Handler(Coach(_coachId)).Handle(new GetLeagueComparisonQuery(_mine.Id, _pelayo.Id, Position.Forward), default);

        Assert.Equal((Position.Forward, 1), (result.ComparedAs, result.PlayersCompared));
        var goals = result.Metrics.Single(m => m.Key == "goals");
        Assert.Equal((0.0, 1.0, 2, 2), (goals.Value!.Value, goals.Best!.Value, goals.Rank!.Value, goals.Ranked));
        // Uno a uno, los de ese puesto: Xuan, su compañero delantero.
        Assert.Equal(["Xuan Menéndez"], result.Peers.Select(p => p.Name));
    }

    [Fact]
    public async Task Someone_outside_the_squad_cannot_see_it()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Handler(Coach(Guid.NewGuid())).Handle(new GetLeagueComparisonQuery(_mine.Id, _pelayo.Id), default));
    }

    [Fact]
    public void Fewer_goals_conceded_is_better()
    {
        IReadOnlyCollection<double> conceded = [0.5, 1, 2];

        Assert.Equal(50, LeagueMetrics.Percentile(1, conceded, lowerIsBetter: true));
        Assert.Equal(2, LeagueMetrics.Rank(1, conceded, lowerIsBetter: true));
        Assert.Equal(1, LeagueMetrics.Rank(0.5, conceded, lowerIsBetter: true));
        Assert.Null(LeagueMetrics.Percentile(1, [1], lowerIsBetter: true));
        Assert.Null(LeagueMetrics.Percentile(null, conceded, lowerIsBetter: false));
    }

    private SquadPlayer Add(Squad squad, string name, Position position, int minutes, int clearances, int goals = 0, bool? publicProfile = null)
    {
        var player = squad.AddPlayer(name, position, null, null, Now);
        if (publicProfile is { } isPublic)
        {
            var account = Player.Register(Guid.NewGuid(), name, position, null, Now);
            account.SetPublicProfile(isPublic);
            squad.LinkPlayer(player.Id, account.Id);
            _accounts.Add(account);
        }
        _totals.Add(new PlayerSeasonDetailTotals(
            SquadPlayerId: player.Id, SquadId: squad.Id, Matches: Math.Max(1, minutes / 90), Minutes: minutes, Goals: goals, Assists: 0,
            Shots: 0, ShotsOnTarget: 0, KeyPasses: 0, Tackles: 0, Interceptions: 0, Saves: 0, Clearances: clearances, Recoveries: 0,
            PassesCompleted: 0, PassesAttempted: 0, GoalsConceded: 0, ConcededMinutes: 0, AverageRating: 6.5));
        return player;
    }

    private GetLeagueComparisonHandler Handler(ICurrentUser user) => new(
        user,
        Stub<ISquadStore>((method, args) => method switch
        {
            nameof(ISquadStore.GetByIdAsync) => Task.FromResult<Squad?>(_mine),
            nameof(ISquadStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Squad>>(new[] { _mine, _open }.Where(s => ((IEnumerable<Guid>)args![0]!).Contains(s.Id)).ToList()),
            _ => throw new NotSupportedException(method),
        }),
        // Lo que devuelve la base: la plantilla propia y las abiertas a solicitudes.
        Stub<IPerformanceStore>((_, _) => Task.FromResult<IReadOnlyList<PlayerSeasonDetailTotals>>(
            _totals.Where(t => t.SquadId == _mine.Id || _open.Visibility == SquadVisibility.Public).ToList())),
        Stub<IPlayerStore>((_, args) => Task.FromResult<IReadOnlyList<Player>>(_accounts.Where(a => ((IEnumerable<Guid>)args![0]!).Contains(a.Id)).ToList())),
        Stub<ITeamStore>((method, _) => method switch
        {
            nameof(ITeamStore.GetByIdAsync) => Task.FromResult<Team?>(_home),
            nameof(ITeamStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Team>>([_home, _rival]),
            _ => throw new NotSupportedException(method),
        }),
        Stub<ICompetitionStore>((_, _) => Task.FromResult<Competition?>(_competition)),
        Stub<IClubStore>((_, _) => Task.FromResult<Club?>(null)),
        TimeProvider.System);

    private static ICurrentUser Coach(Guid coachId) => Stub<ICurrentUser>((method, _) => method switch
    {
        "get_IsAuthenticated" => true,
        "get_UserId" => Guid.NewGuid(),
        "get_CoachId" => coachId,
        "get_AccountType" => AccountType.Coach,
        "get_IsAdmin" => false,
        _ => null,
    });

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var result = DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)result).Call = call;
        return result;
    }
}
