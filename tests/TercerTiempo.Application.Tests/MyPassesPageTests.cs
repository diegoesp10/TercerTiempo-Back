using System.Reflection;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Passes;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Tests;

// «Mis pases»: lo que cada cuenta tiene por canjear, los pases que ha dado (el técnico, los suyos; el club, todos los de
// sus equipos) y de qué partidos puede darlos desde ahí, con las mismas reglas que la pestaña «Pases» del acta interna.
public class MyPassesPageTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task A_coach_sees_the_passes_he_gave_with_who_redeemed_them_and_when()
    {
        var f = new Fixture();

        var given = await f.Handle<ListGivenPassesHandler, ListGivenPassesQuery, GivenPassesDto>(f.CoachUser, new());

        Assert.True(given.CanGive);
        Assert.Equal([f.ByCoachPending.Id, f.ByCoachRedeemed.Id], given.Passes.Select(p => p.Pass.Id));

        var redeemed = given.Passes.Single(p => p.Pass.Id == f.ByCoachRedeemed.Id);
        Assert.Equal(MatchPassStatus.Redeemed, redeemed.Pass.Status);
        Assert.Equal("Analista del Llanes (técnico)", redeemed.Pass.RedeemedBy);
        Assert.NotNull(redeemed.Pass.RedeemedAt);
        Assert.True(redeemed.Pass.IncludesSheet);
        Assert.False(redeemed.Pass.IncludesVideo);
        Assert.Equal("CD Vallobín", redeemed.TeamName);
        Assert.Equal(f.Played.Id, redeemed.Match.Id);
        Assert.Equal("Iván Prieto", redeemed.GivenByCoach);
        Assert.True(redeemed.Pass.CanRevoke);

        var pending = given.Passes.Single(p => p.Pass.Id == f.ByCoachPending.Id);
        Assert.Equal(MatchPassStatus.Pending, pending.Pass.Status);
        Assert.Null(pending.Pass.RedeemedBy);
    }

    [Fact]
    public async Task A_coach_who_left_the_squad_still_sees_his_passes_but_can_neither_revoke_them_nor_give_more()
    {
        var f = new Fixture();
        f.Squad.RemoveStaff(f.CoachId, Now.AddDays(-1));

        var given = await f.Handle<ListGivenPassesHandler, ListGivenPassesQuery, GivenPassesDto>(f.CoachUser, new());
        var giveable = await f.Handle<ListGiveableMatchesHandler, ListGiveableMatchesQuery, IReadOnlyList<GiveableSquadDto>>(f.CoachUser, new());

        Assert.False(given.CanGive);
        Assert.Equal(2, given.Passes.Count);
        Assert.All(given.Passes, p => Assert.False(p.Pass.CanRevoke));
        Assert.Empty(giveable);
    }

    [Fact]
    public async Task The_club_sees_every_pass_of_its_teams_with_who_gave_it()
    {
        var f = new Fixture();

        var given = await f.Handle<ListGivenPassesHandler, ListGivenPassesQuery, GivenPassesDto>(f.ClubUser, new());

        Assert.True(given.CanGive);
        Assert.Equal(
            [f.ByClubPaid.Id, f.ByCoachPending.Id, f.ByCoachRedeemed.Id, f.ByOtherCoach.Id],
            given.Passes.Select(p => p.Pass.Id));
        Assert.DoesNotContain(given.Passes, p => p.Pass.Id == f.RivalPass.Id);
        Assert.Null(given.Passes.Single(p => p.Pass.Id == f.ByClubPaid.Id).GivenByCoach);
        Assert.Equal("Marta Blanco", given.Passes.Single(p => p.Pass.Id == f.ByOtherCoach.Id).GivenByCoach);

        // Uno de pago ya canjeado no se revoca; uno gratis canjeado, sí (quita el acceso).
        Assert.False(given.Passes.Single(p => p.Pass.Id == f.ByClubPaid.Id).Pass.CanRevoke);
        Assert.True(given.Passes.Single(p => p.Pass.Id == f.ByCoachRedeemed.Id).Pass.CanRevoke);
    }

    [Fact]
    public async Task A_player_has_given_no_passes_and_cannot_give_any()
    {
        var f = new Fixture();
        var player = new User(AccountType.Player, PlayerId: Guid.NewGuid());

        var given = await f.Handle<ListGivenPassesHandler, ListGivenPassesQuery, GivenPassesDto>(player, new());
        var giveable = await f.Handle<ListGiveableMatchesHandler, ListGiveableMatchesQuery, IReadOnlyList<GiveableSquadDto>>(player, new());

        Assert.False(given.CanGive);
        Assert.Empty(given.Passes);
        Assert.Empty(giveable);
    }

    [Fact]
    public async Task A_coach_can_give_passes_of_the_played_matches_of_his_squad_saying_what_each_one_has()
    {
        var f = new Fixture();

        var squads = await f.Handle<ListGiveableMatchesHandler, ListGiveableMatchesQuery, IReadOnlyList<GiveableSquadDto>>(f.CoachUser, new());

        var squad = Assert.Single(squads);
        Assert.Equal((f.Squad.Id, "CD Vallobín", "Liga", "2026/2027"), (squad.SquadId, squad.TeamName, squad.CompetitionName, squad.SeasonLabel));
        Assert.Equal([f.Played.Id, f.Earlier.Id], squad.Matches.Select(m => m.Match.Id));
        Assert.Equal((true, false), (squad.Matches[0].HasSheet, squad.Matches[0].HasVideo));
        Assert.Equal((false, true), (squad.Matches[1].HasSheet, squad.Matches[1].HasVideo));
    }

    [Fact]
    public async Task The_club_can_give_passes_of_its_own_squads_only()
    {
        var f = new Fixture();

        var squads = await f.Handle<ListGiveableMatchesHandler, ListGiveableMatchesQuery, IReadOnlyList<GiveableSquadDto>>(f.ClubUser, new());

        Assert.Equal([f.Squad.Id], squads.Select(s => s.SquadId));
    }

    [Fact]
    public async Task Generating_keeps_the_rules_of_the_internal_sheet_whoever_asks()
    {
        var f = new Fixture();

        var byCoach = await f.Create(f.CoachUser, f.Played, sheet: true);
        var byClub = await f.Create(f.ClubUser, f.Played, sheet: true);
        Assert.Equal(MatchPassStatus.Pending, byCoach.Status);
        Assert.Equal(f.CoachId, f.Added.Single(p => p.Id == byCoach.Id).CreatedByCoachId);
        Assert.Equal(f.Club.Id, f.Added.Single(p => p.Id == byClub.Id).CreatedByClubId);

        var notPlayed = await Assert.ThrowsAsync<ConflictException>(() => f.Create(f.CoachUser, f.Upcoming, sheet: true));
        Assert.Equal(ErrorCode.PassMatchNotPlayed, notPlayed.Code);
        var noVideo = await Assert.ThrowsAsync<ConflictException>(() => f.Create(f.CoachUser, f.Played, sheet: false, video: true));
        Assert.Equal(ErrorCode.PassNoVideo, noVideo.Code);
        var noSheet = await Assert.ThrowsAsync<ConflictException>(() => f.Create(f.CoachUser, f.Earlier, sheet: true));
        Assert.Equal(ErrorCode.PassNoSheet, noSheet.Code);

        var rivalClub = await Assert.ThrowsAsync<ForbiddenException>(() => f.Create(f.RivalClubUser, f.Played, sheet: true));
        Assert.Equal(ErrorCode.SquadManagersOnly, rivalClub.Code);
        f.Squad.RemoveStaff(f.CoachId, Now.AddDays(-1));
        var former = await Assert.ThrowsAsync<ForbiddenException>(() => f.Create(f.CoachUser, f.Played, sheet: true));
        Assert.Equal(ErrorCode.SquadManagersOnly, former.Code);
    }

    [Fact]
    public async Task To_redeem_lists_the_passes_only_this_account_can_redeem_first_the_ones_still_valid()
    {
        var f = new Fixture();
        var me = new User(AccountType.Coach, CoachId: Guid.NewGuid());
        var soon = f.GiveTo(me, price: 0, at: Now.AddDays(-25));
        var paid = f.GiveTo(me, price: 300, at: Now.AddDays(-1));
        var expired = f.GiveTo(me, price: 0, at: Now.AddDays(-40));
        var revoked = f.GiveTo(me, price: 0, at: Now.AddDays(-3));
        revoked.Revoke(Now.AddDays(-2));
        var redeemed = f.GiveTo(me, price: 0, at: Now.AddDays(-4));
        redeemed.Redeem(me.UserId!.Value, "Yo (técnico)", Now.AddDays(-3));
        f.GiveTo(me with { UserId = Guid.NewGuid() }, price: 0, at: Now.AddDays(-1));

        var mine = await f.Handle<ListMyPassesHandler, ListMyPassesQuery, MyPassesDto>(me, new());

        Assert.Equal([soon.Id, paid.Id, revoked.Id, expired.Id], mine.ToRedeem.Select(p => p.Id));
        Assert.Equal(
            [MatchPassStatus.Pending, MatchPassStatus.Pending, MatchPassStatus.Revoked, MatchPassStatus.Expired],
            mine.ToRedeem.Select(p => p.Status));
        Assert.Equal(("CD Vallobín", "CD Vallobín", f.Played.Id), (mine.ToRedeem[0].TeamName, mine.ToRedeem[0].ClubName, mine.ToRedeem[0].Match.Id));
        Assert.True(mine.ToRedeem[0].ClubCanCharge);
        // Con precio y sin la cuenta de cobro del club activa, todavía no se puede canjear.
        Assert.False(mine.ToRedeem[1].ClubCanCharge);
        Assert.Equal([redeemed.Id], mine.Passes.Select(p => p.Id));
    }

    [Fact]
    public async Task An_approved_request_whose_pass_expired_no_longer_offers_its_code()
    {
        var f = new Fixture();
        var me = new User(AccountType.Player, PlayerId: Guid.NewGuid());
        var expired = f.GiveTo(me, price: 0, at: Now.AddDays(-40));
        var valid = f.GiveTo(me, price: 0, at: Now.AddDays(-1));
        var asked = new[] { expired, valid }.Select(pass =>
        {
            var request = MatchPassRequest.Create(f.Squad.Id, f.Team.Id, f.Played.Id, f.Club.Id, me.UserId!.Value, "Yo (jugador)", true, false, null, pass.CreatedAt);
            request.Approve(pass.Id, pass.CreatedAt);
            return request;
        }).ToList();
        f.Requests.AddRange(asked);

        var mine = await f.Handle<ListMyPassesHandler, ListMyPassesQuery, MyPassesDto>(me, new());

        Assert.Null(mine.Requests.Single(r => r.Id == asked[0].Id).PassCode);
        Assert.Equal(valid.Code, mine.Requests.Single(r => r.Id == asked[1].Id).PassCode);
    }

    private sealed record User(AccountType Type, Guid? CoachId = null, Guid? ClubId = null, Guid? PlayerId = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId { get; init; } = Guid.NewGuid();
        public AccountType? AccountType => Type;
    }

    private sealed class Fixture
    {
        public Club Club { get; }
        public Club RivalClub { get; }
        public Team Team { get; } = Team.Create("CD Vallobín", "VAL", null);
        public Team Rival { get; } = Team.Create("Real Titánico", "TIT", null);
        public Competition Competition { get; } = Competition.Create("Liga", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
        public Match Played { get; }
        public Match Earlier { get; }
        public Match Upcoming { get; }
        public Squad Squad { get; }
        public Squad RivalSquad { get; }
        public Guid CoachId { get; }
        public Guid OtherCoachId { get; }
        public User CoachUser { get; }
        public User ClubUser { get; }
        public User RivalClubUser { get; }
        public MatchPass ByCoachRedeemed { get; }
        public MatchPass ByCoachPending { get; }
        public MatchPass ByOtherCoach { get; }
        public MatchPass ByClubPaid { get; }
        public MatchPass RivalPass { get; }
        public List<MatchPass> Added { get; } = [];
        public List<MatchPassRequest> Requests { get; } = [];
        private readonly List<MatchPass> _passes = [];
        private readonly List<PlayerMatchPerformance> _performances = [];
        private readonly List<MatchVideo> _videos = [];
        private readonly List<Coach> _coaches = [];

        public Fixture()
        {
            var coach = Coach.Register(Guid.NewGuid(), "Iván Prieto", Now);
            var otherCoach = Coach.Register(Guid.NewGuid(), "Marta Blanco", Now);
            _coaches.AddRange([coach, otherCoach]);
            CoachId = coach.Id;
            OtherCoachId = otherCoach.Id;
            ClubUser = new User(AccountType.Club);
            RivalClubUser = new User(AccountType.Club);
            Club = Club.Register(ClubUser.UserId!.Value, "CD Vallobín", Now);
            RivalClub = Club.Register(RivalClubUser.UserId!.Value, "Real Titánico", Now);
            ClubUser = ClubUser with { ClubId = Club.Id };
            RivalClubUser = RivalClubUser with { ClubId = RivalClub.Id };
            CoachUser = new User(AccountType.Coach, CoachId: CoachId);
            Club.AddTeam(Team.Id, Now);
            RivalClub.AddTeam(Rival.Id, Now);

            var season = Competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
            Competition.MarkCurrent(season.Id);
            Earlier = Match.Schedule(season.Id, 1, Rival.Id, Team.Id, Now.AddDays(-9), null, null);
            Earlier.RecordResult(0, 0, Now.AddDays(-9).AddHours(2));
            Played = Match.Schedule(season.Id, 2, Team.Id, Rival.Id, Now.AddDays(-2), null, null);
            Played.RecordResult(2, 1, Now.AddDays(-2).AddHours(2));
            Upcoming = Match.Schedule(season.Id, 3, Rival.Id, Team.Id, Now.AddDays(5), null, null);

            Squad = Squad.Open(Team.Id, season.Id, Now.AddDays(-30));
            var forward = Squad.AddPlayer("Pelayo Fernández", Position.Forward, null, null, Now.AddDays(-30));
            Squad.AddStaff(CoachId, StaffRole.HeadCoach, Now.AddDays(-30));
            Squad.AddStaff(OtherCoachId, StaffRole.AssistantCoach, Now.AddDays(-30));
            _performances.Add(PlayerMatchPerformance.Record(Squad, forward, Played, SquadEditor.Coach(CoachId),
                new(true, 90, 1, 0, 2, 1, 0, 0, 0, 0, 0, false, null), Now));
            _videos.Add(MatchVideo.Upload(Squad.Id, Team.Id, Earlier.Id, season.Id, CoachId, VideoPart.Full, "Partido", "partido.mp4",
                "video/mp4", 10_000, "videos/partido.mp4", Now));
            RivalSquad = Squad.Open(Rival.Id, season.Id, Now.AddDays(-30));
            RivalSquad.AddStaff(Guid.NewGuid(), StaffRole.HeadCoach, Now.AddDays(-30));

            ByCoachRedeemed = Give(Squad, Played, Club, coachId: CoachId, price: 0, at: Now.AddDays(-2));
            ByCoachRedeemed.Redeem(Guid.NewGuid(), "Analista del Llanes (técnico)", Now.AddDays(-1));
            ByCoachPending = Give(Squad, Played, Club, coachId: CoachId, price: 0, at: Now.AddHours(-5));
            ByOtherCoach = Give(Squad, Earlier, Club, coachId: OtherCoachId, price: 0, at: Now.AddDays(-8));
            ByClubPaid = Give(Squad, Played, Club, coachId: null, price: 500, at: Now.AddHours(-1));
            ByClubPaid.Redeem(Guid.NewGuid(), "Real Titánico", Now.AddMinutes(-30));
            RivalPass = Give(RivalSquad, Played, RivalClub, coachId: null, price: 0, at: Now.AddHours(-3));
        }

        // Uno de una solicitud aprobada: solo lo puede canjear esa cuenta.
        public MatchPass GiveTo(User user, int price, DateTimeOffset at)
        {
            var pass = MatchPass.Create(Squad.Id, Squad.TeamId, Played.Id, Club.Id, true, false, false, price, "EUR", "Para quien lo pidió",
                null, Club.Id, at, TimeSpan.FromDays(30), user.UserId, Guid.NewGuid());
            _passes.Add(pass);
            return pass;
        }

        private MatchPass Give(Squad squad, Match match, Club club, Guid? coachId, int price, DateTimeOffset at)
        {
            var pass = MatchPass.Create(squad.Id, squad.TeamId, match.Id, club.Id, true, false, false, price, "EUR", null,
                coachId, coachId is null ? club.Id : null, at, TimeSpan.FromDays(30));
            _passes.Add(pass);
            return pass;
        }

        public async Task<MatchPassDto> Create(ICurrentUser user, Match match, bool sheet, bool video = false) =>
            await Build<CreateMatchPassHandler>(user).Handle(new(Squad.Id, match.Id, sheet, video, false, 0, null), default);

        public Task<TResult> Handle<THandler, TQuery, TResult>(ICurrentUser user, TQuery query)
            where THandler : Abstractions.Messaging.IQueryHandler<TQuery, TResult>
            where TQuery : Abstractions.Messaging.IQuery<TResult> =>
            Build<THandler>(user).Handle(query, default);

        // Cada dependencia por su tipo, como en las demás pruebas de los pases: una nueva que falte aquí hace fallar la
        // prueba al montarla.
        private THandler Build<THandler>(ICurrentUser user)
        {
            var squads = new[] { Squad, RivalSquad };
            var clubs = new[] { Club, RivalClub };
            var matches = new[] { Played, Earlier, Upcoming };
            var services = new Dictionary<Type, object>
            {
                [typeof(ICurrentUser)] = user,
                [typeof(IMatchPassStore)] = Stub<IMatchPassStore>((method, args) => method switch
                {
                    nameof(IMatchPassStore.GetCreatedByCoachAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(_passes.Where(p => p.CreatedByCoachId == (Guid)args![0]!).ToList()),
                    nameof(IMatchPassStore.GetByClubAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(_passes.Where(p => p.ClubId == (Guid)args![0]!).ToList()),
                    nameof(IMatchPassStore.GetForUserAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(_passes.Where(p => p.ForUserId == (Guid)args![0]!).ToList()),
                    nameof(IMatchPassStore.GetRedeemedByAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(_passes.Where(p => p.RedeemedByUserId == (Guid)args![0]!).ToList()),
                    nameof(IMatchPassStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(_passes.Where(p => ((IEnumerable<Guid>)args![0]!).Contains(p.Id)).ToList()),
                    nameof(IMatchPassStore.Add) => Record((MatchPass)args![0]!),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ISquadStore)] = Stub<ISquadStore>((method, args) => method switch
                {
                    nameof(ISquadStore.GetByIdAsync) => Task.FromResult(squads.FirstOrDefault(s => s.Id == (Guid)args![0]!)),
                    nameof(ISquadStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Squad>>(squads.Where(s => ((IEnumerable<Guid>)args![0]!).Contains(s.Id)).ToList()),
                    nameof(ISquadStore.GetByCoachAsync) => Task.FromResult<IReadOnlyList<Squad>>(squads.Where(s => s.IsStaff((Guid)args![0]!, (DateOnly)args[1]!)).ToList()),
                    nameof(ISquadStore.GetRefsByCoachAsync) => Task.FromResult<IReadOnlyList<SquadRef>>(squads.Where(s => s.IsStaff((Guid)args![0]!, (DateOnly)args[1]!))
                        .Select(s => new SquadRef(s.Id, s.TeamId, s.SeasonId, s.Visibility)).ToList()),
                    nameof(ISquadStore.GetByTeamIdsAsync) => Task.FromResult<IReadOnlyList<Squad>>(squads.Where(s => ((IEnumerable<Guid>)args![0]!).Contains(s.TeamId)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IClubStore)] = Stub<IClubStore>((method, args) => method switch
                {
                    nameof(IClubStore.GetByIdAsync) => Task.FromResult(clubs.FirstOrDefault(c => c.Id == (Guid)args![0]!)),
                    nameof(IClubStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Club>>(clubs.Where(c => ((IEnumerable<Guid>)args![0]!).Contains(c.Id)).ToList()),
                    nameof(IClubStore.GetByUserIdAsync) => Task.FromResult(clubs.FirstOrDefault(c => c.UserId == (Guid)args![0]!)),
                    nameof(IClubStore.GetByTeamAsync) => Task.FromResult(clubs.FirstOrDefault(c => c.Manages((Guid)args![0]!))),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ICoachStore)] = Stub<ICoachStore>((method, args) => method switch
                {
                    nameof(ICoachStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Coach>>(_coaches.Where(c => ((IEnumerable<Guid>)args![0]!).Contains(c.Id)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IMatchStore)] = Stub<IMatchStore>((method, args) => method switch
                {
                    nameof(IMatchStore.GetByIdAsync) => Task.FromResult(matches.FirstOrDefault(m => m.Id == (Guid)args![0]!)),
                    nameof(IMatchStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Match>>(matches.Where(m => ((IEnumerable<Guid>)args![0]!).Contains(m.Id)).ToList()),
                    nameof(IMatchStore.GetTeamMatchesAsync) => Task.FromResult<IReadOnlyList<Match>>(matches.Where(m => m.SeasonId == (Guid)args![0]! && m.Involves((Guid)args[1]!)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ITeamStore)] = Stub<ITeamStore>((method, _) => method switch
                {
                    nameof(ITeamStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Team>>([Team, Rival]),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ICompetitionStore)] = Stub<ICompetitionStore>((method, _) => method switch
                {
                    nameof(ICompetitionStore.GetBySeasonIdsAsync) => Task.FromResult<IReadOnlyList<Competition>>([Competition]),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IPerformanceStore)] = Stub<IPerformanceStore>((method, args) => method switch
                {
                    nameof(IPerformanceStore.GetBySquadAsync) => Task.FromResult<IReadOnlyList<PlayerMatchPerformance>>(_performances.Where(p => p.SquadId == (Guid)args![0]!).ToList()),
                    nameof(IPerformanceStore.GetBySquadAndMatchAsync) => Task.FromResult<IReadOnlyList<PlayerMatchPerformance>>(
                        _performances.Where(p => p.SquadId == (Guid)args![0]! && p.MatchId == (Guid)args[1]!).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IMatchVideoStore)] = Stub<IMatchVideoStore>((method, args) => method switch
                {
                    nameof(IMatchVideoStore.GetBySquadsAsync) => Task.FromResult<IReadOnlyList<MatchVideo>>(_videos.Where(v => ((IEnumerable<Guid>)args![0]!).Contains(v.SquadId)).ToList()),
                    nameof(IMatchVideoStore.GetByMatchAsync) => Task.FromResult<IReadOnlyList<MatchVideo>>(_videos.Where(v => v.MatchId == (Guid)args![0]!).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IMatchPassRequestStore)] = Stub<IMatchPassRequestStore>((method, args) => method switch
                {
                    nameof(IMatchPassRequestStore.GetByRequesterAsync) => Task.FromResult<IReadOnlyList<MatchPassRequest>>(Requests.Where(r => r.RequesterUserId == (Guid)args![0]!).ToList()),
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
                [typeof(IUnitOfWork)] = Stub<IUnitOfWork>((method, _) => method switch
                {
                    nameof(IUnitOfWork.SaveChangesAsync) => Task.FromResult(1),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IOptions<PassOptions>)] = Options.Create(new PassOptions()),
                [typeof(TimeProvider)] = TimeProvider.System,
            };

            var constructor = typeof(THandler).GetConstructors().Single();
            return (THandler)constructor.Invoke(constructor.GetParameters().Select(p => services[p.ParameterType]).ToArray());
        }

        private object? Record(MatchPass pass)
        {
            Added.Add(pass);
            return null;
        }
    }

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var stub = DispatchProxy.Create<T, ClubAsStaffTests.StoreProxy>();
        ((ClubAsStaffTests.StoreProxy)(object)stub).Call = call;
        return stub;
    }
}
