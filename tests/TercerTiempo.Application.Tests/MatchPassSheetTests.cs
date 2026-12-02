using System.Reflection;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Matches;
using TercerTiempo.Application.Matches.GetMatch;
using TercerTiempo.Application.Passes;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Tests;

// Con el pase del acta de un partido se ve toda el acta interna de ese equipo, como la del cuerpo técnico pero sin
// editarla, y sus datos del equipo; las notas del técnico (de cada jugador y del partido) no. Sin pase no llega nada.
public class MatchPassSheetTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task A_sheet_pass_brings_every_column_of_the_internal_sheet_without_the_coach_notes()
    {
        var f = new Fixture();
        var viewer = new Viewer();
        f.GivePass(viewer, f.Squad, f.Played);

        var detail = await f.Handler(viewer).Handle(new(f.Played.Id), default);

        var sheet = detail.Sheets.Single(s => s.SquadId == f.Squad.Id);
        Assert.True(sheet.Visible);
        Assert.False(sheet.Insider);
        Assert.True(sheet.Access?.SheetPass);
        Assert.Equal(["Pelayo Fernández", "Aldo Fabián"], sheet.Entries.Select(e => e.PlayerName));

        var line = sheet.Entries[0];
        Assert.Equal((true, 90, 1, 1, 3, 2), (line.Started, line.MinutesPlayed, line.Goals, line.Assists, line.Shots, line.ShotsOnTarget));
        Assert.Equal((14, 11, 4, 6, 2, 3), (line.PassesAttempted, line.PassesCompleted, line.BallLosses, line.Recoveries, line.Clearances, line.Tackles));
        Assert.Equal((1, 0, 2, 1, false), (line.Interceptions, line.Saves, line.Fouls, line.YellowCards, line.RedCard));
        Assert.Equal(9, line.MatchShirtNumber);
        Assert.NotNull(line.Rating);
        Assert.All(sheet.Entries, e => Assert.Null(e.Notes));

        var team = Assert.IsType<Squads.TeamStats.TeamMatchStatsDto>(sheet.TeamStats);
        Assert.Equal((55, 7, 3, 12, 9), (team.PossessionPct, team.CornersFor, team.CornersAgainst, team.ShotsFor, team.ShotsAgainst));
        Assert.Null(team.Notes);
    }

    [Fact]
    public async Task The_pass_opens_only_the_team_it_was_bought_for()
    {
        var f = new Fixture();
        var viewer = new Viewer();
        f.GivePass(viewer, f.Squad, f.Played);

        var detail = await f.Handler(viewer).Handle(new(f.Played.Id), default);

        var rival = detail.Sheets.Single(s => s.SquadId == f.RivalSquad.Id);
        Assert.False(rival.Visible);
        Assert.Empty(rival.Entries);
        Assert.Null(rival.TeamStats);
        Assert.False(rival.Access?.SheetPass);
    }

    [Fact]
    public async Task Without_a_pass_nothing_of_the_internal_sheet_arrives_even_from_a_public_squad()
    {
        var f = new Fixture();
        f.Squad.SetVisibility(SquadVisibility.Public);

        var stranger = await f.Handler(new Viewer()).Handle(new(f.Played.Id), default);
        var visitor = await f.Handler(new Anonymous()).Handle(new(f.Played.Id), default);

        Assert.All(stranger.Sheets.Concat(visitor.Sheets), s =>
        {
            Assert.False(s.Visible);
            Assert.Empty(s.Entries);
            Assert.Null(s.TeamStats);
        });
        Assert.True(stranger.Sheets.Single(s => s.SquadId == f.Squad.Id).Access?.CanRequest);
    }

    [Fact]
    public async Task A_pass_of_another_match_a_video_only_pass_or_a_revoked_one_do_not_open_the_sheet()
    {
        var f = new Fixture();
        var otherMatch = new Viewer();
        f.GivePass(otherMatch, f.Squad, f.Earlier);
        var videoOnly = new Viewer();
        f.GivePass(videoOnly, f.Squad, f.Played, sheet: false, video: true);
        var revoked = new Viewer();
        f.GivePass(revoked, f.Squad, f.Played, price: 0).RevokedAfterRedeeming(Now);

        foreach (var viewer in new[] { otherMatch, videoOnly, revoked })
        {
            var sheet = (await f.Handler(viewer).Handle(new(f.Played.Id), default)).Sheets.Single(s => s.SquadId == f.Squad.Id);
            Assert.False(sheet.Visible);
            Assert.Empty(sheet.Entries);
            Assert.Null(sheet.TeamStats);
        }
    }

    [Fact]
    public async Task With_the_club_license_expired_the_pass_shows_nothing_until_it_is_renewed()
    {
        var f = new Fixture { TeamLicense = LicenseStatus.Expired };
        var viewer = new Viewer();
        f.GivePass(viewer, f.Squad, f.Played);

        var sheet = (await f.Handler(viewer).Handle(new(f.Played.Id), default)).Sheets.Single(s => s.SquadId == f.Squad.Id);

        Assert.False(sheet.Visible);
        Assert.True(sheet.Access?.SheetPass);
        Assert.Empty(sheet.Entries);
        Assert.Null(sheet.TeamStats);
    }

    [Fact]
    public async Task A_player_of_the_squad_sees_the_notes_of_the_match_and_only_the_note_of_his_own_line()
    {
        var f = new Fixture();
        var me = f.Squad.ActivePlayers.Single(p => p.FullName == "Aldo Fabián");
        var playerId = Guid.NewGuid();
        f.Squad.LinkPlayer(me.Id, playerId);

        var sheet = (await f.Handler(new Viewer(playerId)).Handle(new(f.Played.Id), default)).Sheets.Single(s => s.SquadId == f.Squad.Id);

        Assert.True(sheet.Insider);
        Assert.Equal("Bien en la salida de balón", sheet.Entries.Single(e => e.SquadPlayerId == me.Id).Notes);
        Assert.Null(sheet.Entries.Single(e => e.SquadPlayerId != me.Id).Notes);
        Assert.Equal("Presión alta en la primera parte", sheet.TeamStats?.Notes);
    }

    private sealed record Viewer(Guid? PlayerId = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId { get; } = Guid.NewGuid();
        public AccountType? AccountType => PlayerId is null ? Abstractions.Identity.AccountType.Coach : Abstractions.Identity.AccountType.Player;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
    }

    private sealed record Anonymous : ICurrentUser
    {
        public bool IsAuthenticated => false;
        public Guid? UserId => null;
        public AccountType? AccountType => null;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
    }

    private sealed class Fixture
    {
        public Club Club { get; } = Club.Register(Guid.NewGuid(), "CD Vallobín", Now);
        public Club RivalClub { get; } = Club.Register(Guid.NewGuid(), "Real Titánico", Now);
        public Team Team { get; } = Team.Create("CD Vallobín", "VAL", null);
        public Team Rival { get; } = Team.Create("Real Titánico", "TIT", null);
        public Competition Competition { get; } = Competition.Create("Liga", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
        public Match Played { get; }
        public Match Earlier { get; }
        public Squad Squad { get; }
        public Squad RivalSquad { get; }
        public LicenseStatus TeamLicense { get; init; } = LicenseStatus.Active;
        private readonly List<PlayerMatchPerformance> _performances = [];
        private readonly List<TeamMatchStats> _teamStats = [];
        private readonly List<MatchPass> _passes = [];

        public Fixture()
        {
            var season = Competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
            Competition.MarkCurrent(season.Id);
            Club.AddTeam(Team.Id, Now);
            RivalClub.AddTeam(Rival.Id, Now);
            Earlier = Match.Schedule(season.Id, 1, Rival.Id, Team.Id, Now.AddDays(-9), null, null);
            Earlier.RecordResult(0, 0, Now.AddDays(-9).AddHours(2));
            Played = Match.Schedule(season.Id, 2, Team.Id, Rival.Id, Now.AddDays(-2), null, null);
            Played.RecordResult(2, 1, Now.AddDays(-2).AddHours(2));

            Squad = Squad.Open(Team.Id, season.Id, Now);
            var forward = Squad.AddPlayer("Pelayo Fernández", Position.Forward, null, null, Now);
            var defender = Squad.AddPlayer("Aldo Fabián", Position.Defender, null, null, Now);
            var coachId = Guid.NewGuid();
            Squad.AddStaff(coachId, StaffRole.HeadCoach, Now);
            var editor = SquadEditor.Coach(coachId);
            var starter = PlayerMatchPerformance.Record(Squad, forward, Played, editor,
                new(true, 90, 1, 1, 3, 2, 0, 3, 1, 0, 1, false, "Se cansa al final", Fouls: 2, BallLosses: 4, Recoveries: 6,
                    PassesCompleted: 11, PassesAttempted: 14, Clearances: 2), Now);
            starter.SetOfficialShirtNumber(9);
            _performances.Add(starter);
            _performances.Add(PlayerMatchPerformance.Record(Squad, defender, Played, editor,
                new(false, 30, 0, 0, 0, 0, 0, 1, 0, 0, 0, false, "Bien en la salida de balón", Recoveries: 2), Now));
            _teamStats.Add(TeamMatchStats.Record(Squad, Played, editor,
                new(55, 7, 3, 12, 9, 5, 4, 2, 1, 10, 13, 1, 0, "Presión alta en la primera parte"), Now));

            RivalSquad = Squad.Open(Rival.Id, season.Id, Now);
            var rivalPlayer = RivalSquad.AddPlayer("Hugo Ruano", Position.Midfielder, null, null, Now);
            var rivalCoachId = Guid.NewGuid();
            RivalSquad.AddStaff(rivalCoachId, StaffRole.HeadCoach, Now);
            _performances.Add(PlayerMatchPerformance.Record(RivalSquad, rivalPlayer, Played, SquadEditor.Coach(rivalCoachId),
                new(true, 90, 1, 0, 2, 1, 0, 0, 0, 0, 0, false, null), Now));
            _teamStats.Add(TeamMatchStats.Record(RivalSquad, Played, SquadEditor.Coach(rivalCoachId),
                new(45, 3, 7, 9, 12, 4, 5, 1, 2, 13, 10, 0, 1, null), Now));
        }

        public MatchPass GivePass(Viewer viewer, Squad squad, Match match, bool sheet = true, bool video = false, int price = 500)
        {
            var club = squad == Squad ? Club : RivalClub;
            var pass = MatchPass.Create(squad.Id, squad.TeamId, match.Id, club.Id, sheet, video, false, price, "EUR", null, null, club.Id,
                Now, TimeSpan.FromDays(30));
            pass.Redeem(viewer.UserId!.Value, "Visitante", Now);
            _passes.Add(pass);
            return pass;
        }

        // Cada dependencia por su tipo: la consulta tiene muchas y así la prueba no se rompe si cambian de orden. Una nueva
        // que falte aquí hace fallar la prueba al montarla.
        public GetMatchHandler Handler(ICurrentUser user)
        {
            var services = new Dictionary<Type, object>
            {
                [typeof(ICurrentUser)] = user,
                [typeof(IMatchStore)] = Stub<IMatchStore>((method, args) => method switch
                {
                    nameof(IMatchStore.GetByIdAsync) => Task.FromResult(new[] { Played, Earlier }.FirstOrDefault(m => m.Id == (Guid)args![0]!)),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ITeamStore)] = Stub<ITeamStore>((method, _) => method switch
                {
                    nameof(ITeamStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Team>>([Team, Rival]),
                    nameof(ITeamStore.GetRosterAsync) => Task.FromResult<IReadOnlyList<RosterEntry>>([]),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ISquadStore)] = Stub<ISquadStore>((method, _) => method switch
                {
                    nameof(ISquadStore.GetByTeamIdsAsync) => Task.FromResult<IReadOnlyList<Squad>>([Squad, RivalSquad]),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IPerformanceStore)] = Stub<IPerformanceStore>((method, args) => method switch
                {
                    nameof(IPerformanceStore.GetBySquadAndMatchAsync) => Task.FromResult<IReadOnlyList<PlayerMatchPerformance>>(
                        _performances.Where(p => p.SquadId == (Guid)args![0]! && p.MatchId == (Guid)args[1]!).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IClubStore)] = Stub<IClubStore>((method, args) => method switch
                {
                    nameof(IClubStore.GetByIdAsync) => Task.FromResult(new[] { Club, RivalClub }.FirstOrDefault(c => c.Id == (Guid)args![0]!)),
                    nameof(IClubStore.GetByTeamAsync) => Task.FromResult(new[] { Club, RivalClub }.FirstOrDefault(c => c.Manages((Guid)args![0]!))),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ICompetitionStore)] = Stub<ICompetitionStore>((_, _) => Task.FromResult<Competition?>(Competition)),
                [typeof(ILicenseGate)] = Stub<ILicenseGate>((method, _) => method switch
                {
                    nameof(ILicenseGate.StatusForTeamAsync) => Task.FromResult(TeamLicense),
                    nameof(ILicenseGate.CanAccessSquadAsync) => Task.FromResult(TeamLicense != LicenseStatus.Expired),
                    nameof(ILicenseGate.IsViewerLicensedAsync) => Task.FromResult(true),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IMatchPassStore)] = Stub<IMatchPassStore>((method, args) => method switch
                {
                    nameof(IMatchPassStore.GetRedeemedByAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(
                        _passes.Where(p => p.RedeemedByUserId == (Guid)args![0]!).ToList()),
                    nameof(IMatchPassStore.GetBySquadMatchAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(
                        _passes.Where(p => p.SquadId == (Guid)args![0]! && p.MatchId == (Guid)args[1]!).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IMatchPassRequestStore)] = Stub<IMatchPassRequestStore>((method, _) => method switch
                {
                    nameof(IMatchPassRequestStore.GetByRequesterAsync) => Task.FromResult<IReadOnlyList<MatchPassRequest>>([]),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IMatchPassPriceStore)] = Stub<IMatchPassPriceStore>((method, _) => method switch
                {
                    nameof(IMatchPassPriceStore.GetAsync) => Task.FromResult<MatchPassPrice?>(null),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IClubPayoutAccountStore)] = Stub<IClubPayoutAccountStore>((method, _) => method switch
                {
                    nameof(IClubPayoutAccountStore.GetByClubAsync) => Task.FromResult<ClubPayoutAccount?>(null),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IMatchVideoStore)] = Stub<IMatchVideoStore>((method, _) => method switch
                {
                    nameof(IMatchVideoStore.GetByMatchAsync) => Task.FromResult<IReadOnlyList<MatchVideo>>([]),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ITeamMatchStatsStore)] = Stub<ITeamMatchStatsStore>((method, args) => method switch
                {
                    nameof(ITeamMatchStatsStore.GetAsync) => Task.FromResult(_teamStats.FirstOrDefault(s => s.SquadId == (Guid)args![0]! && s.MatchId == (Guid)args[1]!)),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IOptions<PassOptions>)] = Options.Create(new PassOptions()),
                [typeof(TimeProvider)] = TimeProvider.System,
            };

            var constructor = typeof(GetMatchHandler).GetConstructors().Single();
            return (GetMatchHandler)constructor.Invoke(constructor.GetParameters().Select(p => services[p.ParameterType]).ToArray());
        }
    }

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var stub = DispatchProxy.Create<T, ClubAsStaffTests.StoreProxy>();
        ((ClubAsStaffTests.StoreProxy)(object)stub).Call = call;
        return stub;
    }
}
