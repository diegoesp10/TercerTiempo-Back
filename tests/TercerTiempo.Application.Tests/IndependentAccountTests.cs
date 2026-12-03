using System.Reflection;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Auth;
using TercerTiempo.Application.Auth.Register;
using TercerTiempo.Application.Clubs.Invitations;
using TercerTiempo.Application.Coaches.Appointments;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Passes;
using TercerTiempo.Application.Personal;
using TercerTiempo.Application.Trainings;
using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Follows;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Standings;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Trainings;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Tests;

// Las cuentas sin club (jugador o entrenador independiente): su licencia individual abre sus herramientas propias y,
// al entrenador, la previa; nunca lo interno de un club. Y lo propio de cada cuenta no existe para las demás.
public class IndependentAccountTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly DateOnly Today = SquadAccess.Today(TimeProvider.System);

    private readonly Club _club = Club.Register(Guid.NewGuid(), "CD Vallobín", Now);
    private readonly Guid _teamId = Guid.NewGuid();
    private readonly Team _team = Team.Create("Real Avilés B", "AVI", null);
    private readonly Squad _squad;
    private readonly MatchVideo _video;
    private readonly List<AccountLicense> _added = [];
    private readonly FollowStoreFake _follows = new();
    private readonly ExerciseStoreFake _exercises = new();
    private readonly PlannedStoreFake _planned = new();
    private int _saves;

    public IndependentAccountTests()
    {
        _club.AddTeam(_teamId, Now);
        _squad = Squad.Open(_teamId, Guid.NewGuid(), Now);
        _video = MatchVideo.Upload(_squad.Id, _teamId, Guid.NewGuid(), _squad.SeasonId, null, VideoPart.Full, "Partido", "partido.mp4", "video/mp4",
            50_000_000, "clave", Now, _club.Id);
    }

    [Fact]
    public async Task The_individual_license_of_a_coach_opens_the_own_tools_but_never_the_data_of_a_club()
    {
        var coachId = Guid.NewGuid();
        var user = new Account(CoachId: coachId);
        var gate = Gate(coachLicense: AccountLicense.StartForCoach(coachId, Today, 30, Now));

        Assert.True(await gate.HasAccountLicenseAsync(user, default));
        Assert.False(await gate.IsViewerLicensedAsync(user, default));

        var squad = await Assert.ThrowsAsync<ForbiddenException>(() => gate.EnsureSquadAccessAsync(_squad.Id, user, default));
        Assert.Equal(ErrorCode.LicenseViewerRequired, squad.Code);
        var video = await Assert.ThrowsAsync<ForbiddenException>(() => gate.EnsureVideoAccessAsync(_video.Id, user, default));
        Assert.Equal(ErrorCode.LicenseViewerRequired, video.Code);
    }

    [Fact]
    public async Task The_individual_license_of_a_player_opens_nothing_of_any_squad()
    {
        var playerId = Guid.NewGuid();
        var user = new Account(PlayerId: playerId);
        var gate = Gate(playerLicense: AccountLicense.StartForPlayer(playerId, Today, 30, Now));

        Assert.True(await gate.HasAccountLicenseAsync(user, default));
        Assert.False(await gate.IsViewerLicensedAsync(user, default));

        var squad = await Assert.ThrowsAsync<ForbiddenException>(() => gate.EnsureSquadAccessAsync(_squad.Id, user, default));
        Assert.Equal(ErrorCode.LicenseViewerRequired, squad.Code);
    }

    [Fact]
    public async Task When_the_trial_ends_without_paying_the_own_tools_close()
    {
        var coachId = Guid.NewGuid();
        var user = new Account(CoachId: coachId);
        var gate = Gate(coachLicense: AccountLicense.StartForCoach(coachId, Today.AddDays(-40), 30, Now));

        Assert.False(await gate.HasAccountLicenseAsync(user, default));
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => gate.EnsureAccountLicenseAsync(user, default));
        Assert.Equal(ErrorCode.LicenseAccountRequired, error.Code);
    }

    [Fact]
    public async Task Who_was_already_in_the_app_and_has_no_club_starts_the_trial_the_first_day_it_is_needed()
    {
        var coachId = Guid.NewGuid();

        Assert.True(await Gate().HasAccountLicenseAsync(new Account(CoachId: coachId), default));

        var trial = Assert.Single(_added);
        Assert.Equal(LicenseHolder.Coach, trial.Holder);
        Assert.Equal(coachId, trial.CoachId);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public async Task Following_twice_keeps_one_and_past_the_limit_it_is_a_conflict()
    {
        var coach = new Account(CoachId: Guid.NewGuid());
        var handler = FollowWith(coach, Teams());

        var first = await handler.Handle(new(FollowKind.Team, _team.Id, null, " Presiona alto "), default);
        var again = await handler.Handle(new(FollowKind.Team, _team.Id, null, null), default);

        Assert.Equal(first.Id, again.Id);
        Assert.Equal("Presiona alto", again.Note);
        Assert.Equal("Real Avilés B", again.Team.Name);
        Assert.Single(_follows.Items);

        var owner = FollowOwner.ForCoach(coach.CoachId!.Value);
        while (_follows.Items.Count < Follow.MaxPerAccount)
            _follows.Add(Follow.Team(owner, Guid.NewGuid(), null, Now));

        var error = await Assert.ThrowsAsync<ConflictException>(() => handler.Handle(new(FollowKind.Team, Guid.NewGuid(), null, null), default));
        Assert.Equal(ErrorCode.FollowLimit, error.Code);
    }

    [Fact]
    public async Task A_player_withdrawn_by_the_club_stops_showing_and_cannot_be_followed()
    {
        var entry = RosterEntry.Create(_team.Id, Guid.NewGuid(), "Pelayo Fernández", Position.Forward, null, Now);
        var coach = new Account(CoachId: Guid.NewGuid());
        var teams = Teams(entry);

        var followed = await FollowWith(coach, teams).Handle(new(FollowKind.Player, null, entry.Id, null), default);
        Assert.Equal("Pelayo Fernández", followed.Player!.FullName);
        Assert.False(followed.Withdrawn);

        entry.Hide();

        var card = Assert.Single(await new ListFollowsHandler(coach, Licensed(), _follows, Cards(teams)).Handle(new(), default));
        Assert.True(card.Withdrawn);
        Assert.Null(card.Player);

        var error = await Assert.ThrowsAsync<NotFoundException>(() =>
            FollowWith(new Account(PlayerId: Guid.NewGuid()), teams).Handle(new(FollowKind.Player, null, entry.Id, null), default));
        Assert.Equal(ErrorCode.RosterEntryNotFound, error.Code);
    }

    [Fact]
    public async Task Nobody_sees_or_touches_the_follows_of_another_account()
    {
        var mine = new Account(CoachId: Guid.NewGuid());
        var other = new Account(PlayerId: Guid.NewGuid());
        var teams = Teams();
        var followed = await FollowWith(mine, teams).Handle(new(FollowKind.Team, _team.Id, null, "Solo mía"), default);

        Assert.Empty(await new ListFollowsHandler(other, Licensed(), _follows, Cards(teams)).Handle(new(), default));
        var note = await Assert.ThrowsAsync<NotFoundException>(() =>
            new UpdateFollowNoteHandler(other, Licensed(), _follows, Cards(teams), Unit(), TimeProvider.System).Handle(new(followed.Id, "Mía"), default));
        Assert.Equal(ErrorCode.FollowNotFound, note.Code);
        await Assert.ThrowsAsync<NotFoundException>(() => new UnfollowHandler(other, Licensed(), _follows, Unit()).Handle(new(followed.Id), default));

        Assert.Equal("Solo mía", Assert.Single(_follows.Items).Note);
    }

    [Fact]
    public async Task A_club_cannot_follow_and_without_license_following_is_closed()
    {
        var club = await Assert.ThrowsAsync<ForbiddenException>(() =>
            new ListFollowsHandler(new Account(ClubId: Guid.NewGuid()), Licensed(), _follows, Cards(Teams())).Handle(new(), default));
        Assert.Equal(ErrorCode.FollowAccountOnly, club.Code);

        var coach = new Account(CoachId: Guid.NewGuid());
        var closed = await Assert.ThrowsAsync<ForbiddenException>(() =>
            new ListFollowsHandler(coach, Licensed(false), _follows, Cards(Teams())).Handle(new(), default));
        Assert.Equal(ErrorCode.LicenseAccountRequired, closed.Code);

        // Los botones «Seguir» preguntan sin error: sin licencia, o siendo un club, la respuesta es que no.
        Assert.False((await new GetFollowTargetsHandler(coach, Licensed(false), _follows).Handle(new(), default)).CanFollow);
        Assert.False((await new GetFollowTargetsHandler(new Account(ClubId: Guid.NewGuid()), Licensed(), _follows).Handle(new(), default)).CanFollow);
        Assert.True((await new GetFollowTargetsHandler(coach, Licensed(), _follows).Handle(new(), default)).CanFollow);
    }

    [Fact]
    public async Task Only_coaches_have_a_library_and_a_planner()
    {
        var player = new Account(PlayerId: Guid.NewGuid());

        var library = await Assert.ThrowsAsync<ForbiddenException>(() => new ListMyExercisesHandler(player, Licensed(), _exercises).Handle(new(), default));
        Assert.Equal(ErrorCode.PersonalToolsCoachOnly, library.Code);
        var planner = await Assert.ThrowsAsync<ForbiddenException>(() =>
            new ListMyPlannedSessionsHandler(player, Licensed(), _planned).Handle(new(Today, Today.AddDays(6)), default));
        Assert.Equal(ErrorCode.PersonalToolsCoachOnly, planner.Code);
    }

    [Fact]
    public async Task The_library_and_the_planner_of_another_coach_or_of_a_squad_do_not_exist()
    {
        var owner = Guid.NewGuid();
        var other = new Account(CoachId: Guid.NewGuid());
        var exercise = Exercise.CreatePersonal(owner, "Rondo 4x2", ExerciseType.Technical, 15, null, null, Now);
        var squadExercise = Exercise.Create(_squad, SquadEditor.Club(_club), "Salida de balón", ExerciseType.Tactical, 20, null, null, Now);
        _exercises.Add(exercise);
        _exercises.Add(squadExercise);
        var session = PlannedSession.Plan(owner, TrainingKind.Season, null, Now.AddDays(1), 90, null, null, [], Now);
        _planned.Add(session);

        foreach (var id in new[] { exercise.Id, squadExercise.Id })
        {
            var update = await Assert.ThrowsAsync<NotFoundException>(() =>
                new UpdateMyExerciseHandler(other, Licensed(), _exercises, Unit(), TimeProvider.System).Handle(new(id, "Mío", ExerciseType.Game, 10, null, null), default));
            Assert.Equal(ErrorCode.ExerciseNotFound, update.Code);
            await Assert.ThrowsAsync<NotFoundException>(() => new DeleteMyExerciseHandler(other, Licensed(), _exercises, Unit()).Handle(new(id), default));
        }
        Assert.Empty(await new ListMyExercisesHandler(other, Licensed(), _exercises).Handle(new(), default));

        var get = await Assert.ThrowsAsync<NotFoundException>(() => new GetMyPlannedSessionHandler(other, Licensed(), _planned).Handle(new(session.Id), default));
        Assert.Equal(ErrorCode.PlannedSessionNotFound, get.Code);
        await Assert.ThrowsAsync<NotFoundException>(() => new DeleteMyPlannedSessionHandler(other, Licensed(), _planned, Unit()).Handle(new(session.Id), default));

        Assert.Equal(2, _exercises.Items.Count);
        Assert.Single(_planned.Items);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public async Task A_planned_session_only_links_exercises_of_its_own_library()
    {
        var coachId = Guid.NewGuid();
        var own = Exercise.CreatePersonal(coachId, "Rondo 4x2", ExerciseType.Technical, 15, null, null, Now);
        var foreign = Exercise.CreatePersonal(Guid.NewGuid(), "Partido reducido", ExerciseType.Game, 25, null, null, Now);
        _exercises.Add(own);
        _exercises.Add(foreign);

        var session = await new PlanMySessionHandler(new Account(CoachId: coachId), Licensed(), _planned, _exercises, Unit(), TimeProvider.System).Handle(new(
            TrainingKind.Season, "Martes", Now.AddDays(1), 60, "Campo 2", null,
            [
                new(own.Id, own.Name, own.Type, 15, null),
                new(foreign.Id, foreign.Name, foreign.Type, 25, null),
                new(null, "Estiramientos", ExerciseType.Cooldown, 10, null),
            ]), default);

        Assert.Equal(new Guid?[] { own.Id, null, null }, session.Items.Select(i => i.ExerciseId));
        Assert.Equal(50, session.DurationMinutes);
        Assert.Single(_planned.Items);
    }

    [Fact]
    public async Task Copying_between_libraries_needs_being_on_the_staff_of_the_squad()
    {
        var coachId = Guid.NewGuid();
        var user = new Account(CoachId: coachId);
        var own = Exercise.CreatePersonal(coachId, "Rondo 4x2", ExerciseType.Technical, 15, null, null, Now);
        var theirs = Exercise.Create(_squad, SquadEditor.Club(_club), "Salida de balón", ExerciseType.Tactical, 20, null, null, Now);
        _exercises.Add(own);
        _exercises.Add(theirs);
        var squads = Fake<ISquadStore>((nameof(ISquadStore.GetByIdAsync), _ => Task.FromResult<Squad?>(_squad)));

        var to = await Assert.ThrowsAsync<ForbiddenException>(() =>
            new CopyMyExercisesToSquadHandler(user, Licensed(), squads, Fake<ICoachStore>(), Fake<IClubStore>(), _exercises, Unit(), TimeProvider.System)
                .Handle(new(_squad.Id, [own.Id]), default));
        Assert.Equal(ErrorCode.SquadStaffOnly, to.Code);
        var from = await Assert.ThrowsAsync<ForbiddenException>(() =>
            new CopySquadExercisesToMineHandler(user, Licensed(), squads, Fake<IClubStore>(), _exercises, Unit(), TimeProvider.System)
                .Handle(new(_squad.Id, [theirs.Id]), default));
        Assert.Equal(ErrorCode.SquadStaffOnly, from.Code);

        Assert.Equal(2, _exercises.Items.Count);
    }

    [Fact]
    public async Task On_the_staff_the_own_library_goes_to_the_squad_with_one_click_without_repeating()
    {
        var coach = Coach.Register(Guid.NewGuid(), "Marta Álvarez", Now);
        var user = new Account(CoachId: coach.Id);
        var squad = Squad.Create(_teamId, Guid.NewGuid(), coach.Id, Now);
        var rondo = Exercise.CreatePersonal(coach.Id, "Rondo 4x2", ExerciseType.Technical, 15, null, null, Now);
        var game = Exercise.CreatePersonal(coach.Id, "Partido reducido", ExerciseType.Game, 25, null, null, Now);
        _exercises.Add(rondo);
        _exercises.Add(game);
        _exercises.Add(Exercise.Create(squad, SquadEditor.Coach(coach.Id), " rondo 4X2 ", ExerciseType.Technical, 12, null, null, Now));
        var squads = Fake<ISquadStore>((nameof(ISquadStore.GetByIdAsync), _ => Task.FromResult<Squad?>(squad)));
        var coaches = Fake<ICoachStore>((nameof(ICoachStore.GetByUserIdAsync), _ => Task.FromResult<Coach?>(coach)));

        var copied = await new CopyMyExercisesToSquadHandler(user, Licensed(), squads, coaches, Fake<IClubStore>(), _exercises, Unit(), TimeProvider.System)
            .Handle(new(squad.Id, [rondo.Id, game.Id]), default);

        Assert.Equal(1, copied.Copied);
        Assert.Equal(1, copied.Skipped);
        Assert.Equal(2, copied.Library.Count);
        Assert.Equal(2, _exercises.Items.Count(e => e.SquadId == squad.Id));
        Assert.Equal(2, _exercises.Items.Count(e => e.CoachId == coach.Id));
    }

    [Fact]
    public void Without_club_there_is_no_code_but_a_name_and_for_players_a_position()
    {
        var validator = new RegisterValidator();

        Assert.Contains(validator.Validate(Register(AccountType.Club, "CD Vallobín")).Errors, e => e.ErrorCode == ErrorCode.AuthIndependentNotForClubs);
        Assert.Contains(validator.Validate(Register(AccountType.Player, "Pelayo Fernández")).Errors, e => e.ErrorCode == ErrorCode.AuthPositionRequired);
        Assert.Contains(validator.Validate(Register(AccountType.Player, null, Position.Forward)).Errors, e => e.PropertyName == nameof(RegisterCommand.DisplayName));
        Assert.Contains(validator.Validate(Register(AccountType.Coach, " ")).Errors, e => e.PropertyName == nameof(RegisterCommand.DisplayName));
        Assert.True(validator.Validate(Register(AccountType.Player, "Pelayo Fernández", Position.Forward)).IsValid);
        Assert.True(validator.Validate(Register(AccountType.Coach, "Marta Álvarez")).IsValid);

        // Con club, el código sigue siendo obligatorio.
        Assert.Contains(validator.Validate(Register(AccountType.Coach, "Marta Álvarez") with { Independent = false }).Errors,
            e => e.ErrorCode == ErrorCode.AuthAccessCodeRequired);
        Assert.Contains(validator.Validate(Register(AccountType.Player, "Pelayo Fernández", Position.Forward) with { Independent = false }).Errors,
            e => e.ErrorCode == ErrorCode.AuthInviteCodeRequired);
    }

    [Fact]
    public async Task A_coach_without_club_registers_with_the_trial_of_the_individual_license_in_one_save()
    {
        var f = new Registration();

        var response = await f.Handler().Handle(Register(AccountType.Coach, " Marta Álvarez "), default);

        var coach = Assert.Single(f.Coaches);
        Assert.Equal("Marta Álvarez", coach.DisplayName);
        Assert.Equal((LicenseHolder.Coach, coach.Id), Assert.Single(f.Trials));
        Assert.Equal(1, f.Saves);
        Assert.True(response.Account.Independent);
        Assert.Empty(response.Account.Coach!.Squads);
    }

    [Fact]
    public async Task A_player_without_club_registers_with_name_and_position_and_no_squad()
    {
        var f = new Registration();

        var response = await f.Handler().Handle(Register(AccountType.Player, "Pelayo Fernández", Position.Defender), default);

        var player = Assert.Single(f.Players);
        Assert.Equal("Pelayo Fernández", player.DisplayName);
        Assert.Equal(Position.Defender, player.Position);
        Assert.Equal((LicenseHolder.Player, player.Id), Assert.Single(f.Trials));
        Assert.Equal(1, f.Saves);
        Assert.True(response.Account.Independent);
        Assert.Null(response.Account.Player!.Squad);
    }

    private static RegisterCommand Register(AccountType type, string? name, Position? position = null) =>
        new("nuevo@example.com", "Prueba1234!", "Prueba1234!", name, type, position, null, null, Independent: true);

    private LicenseGate Gate(AccountLicense? coachLicense = null, AccountLicense? playerLicense = null) => new(
        Fake<ILicenseStore>(
            (nameof(ILicenseStore.GetByClubAsync), _ => Task.FromResult<AccountLicense?>(AccountLicense.StartForClub(_club.Id, Today, 30, Now))),
            (nameof(ILicenseStore.GetByCoachAsync), _ => Task.FromResult(coachLicense)),
            (nameof(ILicenseStore.GetByPlayerAsync), _ => Task.FromResult(playerLicense)),
            (nameof(ILicenseStore.Add), args => Run(() => _added.Add((AccountLicense)args[0]!)))),
        Fake<IClubStore>((nameof(IClubStore.GetByTeamAsync), _ => Task.FromResult<Club?>(_club))),
        Fake<ISquadStore>(
            (nameof(ISquadStore.GetByIdAsync), _ => Task.FromResult<Squad?>(_squad)),
            (nameof(ISquadStore.GetAccessAsync), _ => Task.FromResult<SquadAccessRow?>(new SquadAccessRow(_squad.Id, _teamId, _squad.SeasonId, false, false, false)))),
        Fake<IMatchVideoStore>((nameof(IMatchVideoStore.GetByIdAsync), _ => Task.FromResult<MatchVideo?>(_video))),
        Fake<IMatchPassStore>(),
        Fake<IPlayerStore>(),
        Unit(),
        Fake<ILicensingCatalog>((nameof(ILicensingCatalog.GetAsync), _ => Task.FromResult(LicensingSettings.CreateDefault(Now)))),
        TimeProvider.System);

    // Sin club, lo detallado de un partido llega con un pase: la respuesta del club a la solicitud va a la campanita de
    // quien la pidió (jugador, técnico o club), con lo que le da de verdad.
    [Fact]
    public async Task A_player_without_club_hears_that_the_club_accepted_the_pass_request()
    {
        var scene = new PassScene();
        var player = Player.Register(Guid.NewGuid(), "Nora Álvarez", Position.Midfielder, null, Now);
        scene.Players.Add(player);

        await scene.Approve(scene.Ask(player.UserId, sheet: true, video: true), sheet: true);

        var alert = Assert.Single(scene.Alerts);
        Assert.Equal((AlertKind.PassRequestAnswered, player.Id, null, null), (alert.Kind, alert.PlayerId, alert.CoachId, alert.ClubId));
        Assert.Equal(("Solicitud de acceso aceptada", "/mis-pases?tab=por-canjear"), (alert.Title, alert.Link));
        Assert.StartsWith("CD Vallobín acepta tu solicitud: puedes ver el acta interna del CD Vallobín - Real Titánico. Canjea el pase", alert.Message);
    }

    [Fact]
    public async Task A_coach_without_club_hears_that_the_club_rejected_the_pass_request()
    {
        var scene = new PassScene();
        var coach = Coach.Register(Guid.NewGuid(), "Marta Prieto", Now);
        scene.Coaches.Add(coach);

        await scene.Reject(scene.Ask(coach.UserId, sheet: false, video: true));

        var alert = Assert.Single(scene.Alerts);
        Assert.Equal((AlertKind.PassRequestAnswered, null, coach.Id, null), (alert.Kind, alert.PlayerId, alert.CoachId, alert.ClubId));
        Assert.Equal(("Solicitud de acceso rechazada", "/mis-pases?tab=solicitudes"), (alert.Title, alert.Link));
        Assert.Equal("CD Vallobín ha rechazado tu solicitud para ver el vídeo del CD Vallobín - Real Titánico.", alert.Message);
    }

    [Fact]
    public async Task Another_club_gets_the_answer_and_an_account_without_profile_gets_none()
    {
        var scene = new PassScene();
        var rival = Club.Register(Guid.NewGuid(), "Real Titánico", Now);
        scene.OtherClubs.Add(rival);

        await scene.Approve(scene.Ask(rival.UserId), sheet: true);
        await scene.Reject(scene.Ask(Guid.NewGuid()));

        var alert = Assert.Single(scene.Alerts);
        Assert.Equal((null, null, rival.Id), (alert.PlayerId, alert.CoachId, alert.ClubId));
    }

    private static ILicenseGate Licensed(bool licensed = true) => Fake<ILicenseGate>(
        (nameof(ILicenseGate.EnsureAccountLicenseAsync), _ => licensed ? Task.CompletedTask : Task.FromException(new ForbiddenException(ErrorCode.LicenseAccountRequired))),
        (nameof(ILicenseGate.HasAccountLicenseAsync), _ => Task.FromResult(licensed)));

    // El equipo existe sea cual sea su id: lo que se prueba es el seguimiento, no la búsqueda del equipo.
    private ITeamStore Teams(params RosterEntry[] entries) => Fake<ITeamStore>(
        (nameof(ITeamStore.GetByIdAsync), _ => Task.FromResult<Team?>(_team)),
        (nameof(ITeamStore.GetByIdsAsync), _ => Task.FromResult<IReadOnlyList<Team>>([_team])),
        (nameof(ITeamStore.GetRosterEntryAsync), args => Task.FromResult(entries.FirstOrDefault(e => e.Id == (Guid)args[0]!))),
        (nameof(ITeamStore.GetRosterEntriesAsync), _ => Task.FromResult<IReadOnlyList<RosterEntry>>(entries)),
        (nameof(ITeamStore.GetRosterAsync), _ => Task.FromResult<IReadOnlyList<RosterEntry>>(entries.Where(e => !e.Hidden).ToList())));

    private static FollowCards Cards(ITeamStore teams) => new(
        teams, Fake<ICompetitionStore>(), Fake<IStandingStore>(), Fake<IMatchStore>(), Fake<IOfficialSheetStore>(),
        Fake<TercerTiempo.Application.Seasons.ISeasonContext>(), new PublicDataCache(TimeProvider.System), TimeProvider.System);

    private FollowHandler FollowWith(ICurrentUser user, ITeamStore teams) =>
        new(user, Licensed(), _follows, teams, Cards(teams), Unit(), TimeProvider.System);

    private IUnitOfWork Unit() => Fake<IUnitOfWork>((nameof(IUnitOfWork.SaveChangesAsync), _ => Task.FromResult(++_saves)));

    private static object? Run(Action action)
    {
        action();
        return null;
    }

    private sealed record Account(Guid? PlayerId = null, Guid? CoachId = null, Guid? ClubId = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId { get; } = Guid.NewGuid();
        public AccountType? AccountType => PlayerId is not null ? Abstractions.Identity.AccountType.Player
            : CoachId is not null ? Abstractions.Identity.AccountType.Coach
            : Abstractions.Identity.AccountType.Club;
    }

    private sealed class Registration
    {
        public List<Player> Players { get; } = [];
        public List<Coach> Coaches { get; } = [];
        public List<(LicenseHolder Holder, Guid Id)> Trials { get; } = [];
        public int Saves { get; private set; }

        public RegisterHandler Handler()
        {
            var identity = Fake<IIdentityService>(
                (nameof(IIdentityService.CreateUserAsync), _ => Task.FromResult(Guid.NewGuid())),
                (nameof(IIdentityService.GetSessionStampAsync), _ => Task.FromResult("sello")));
            var players = Fake<IPlayerStore>(
                (nameof(IPlayerStore.Add), args => Run(() => Players.Add((Player)args[0]!))),
                (nameof(IPlayerStore.GetByUserIdAsync), args => Task.FromResult(Players.FirstOrDefault(p => p.UserId == (Guid)args[0]!))));
            var coaches = Fake<ICoachStore>(
                (nameof(ICoachStore.Add), args => Run(() => Coaches.Add((Coach)args[0]!))),
                (nameof(ICoachStore.GetByUserIdAsync), args => Task.FromResult(Coaches.FirstOrDefault(c => c.UserId == (Guid)args[0]!))));
            // Con club se canjea un código; sin club, nada de eso: solo la prueba de su licencia.
            var licenses = Fake<ILicenseGate>((nameof(ILicenseGate.StartIndividualTrialAsync), args =>
            {
                Trials.Add(((LicenseHolder)args[0]!, (Guid)args[1]!));
                return Task.FromResult(AccountLicense.StartForCoach(Guid.NewGuid(), Today, 30, Now));
            }));
            var appointments = Fake<ICoachAppointmentStore>();
            var squads = Fake<ISquadStore>();
            var teams = Fake<ITeamStore>();
            var stores = new AccountStores(players, coaches, Fake<IClubStore>(), appointments, squads, teams, Fake<ICompetitionStore>(), licenses,
                TimeProvider.System, Fake<TercerTiempo.Application.Seasons.ISeasonContext>());

            return new RegisterHandler(
                identity,
                stores,
                new AppointmentRedemption(appointments, squads, teams, licenses),
                Fake<IClubInvitationStore>(),
                Options.Create(new RegistrationOptions()),
                Fake<IUnitOfWork>((nameof(IUnitOfWork.SaveChangesAsync), _ => Task.FromResult(++Saves))),
                Fake<ITokenService>((nameof(ITokenService.CreateToken), _ => new AuthToken("token", Now.AddHours(1)))),
                new TestAuthSessions(),
                NoVerificationEmail.Sender(stores));
        }
    }

    // Un partido jugado del CD Vallobín con su acta interna, y la cuenta de su club, que contesta las solicitudes.
    private sealed class PassScene
    {
        private readonly Account _manager;
        private readonly Club _club = Club.Register(Guid.NewGuid(), "CD Vallobín", Now);
        private readonly Team _home = Team.Create("CD Vallobín", "VAL", null);
        private readonly Team _away = Team.Create("Real Titánico", "TIT", null);
        private readonly Match _match;
        private readonly Squad _squad;
        private readonly PlayerMatchPerformance _line;

        public List<Player> Players { get; } = [];
        public List<Coach> Coaches { get; } = [];
        public List<Club> OtherClubs { get; } = [];
        public List<Alert> Alerts { get; } = [];

        public PassScene()
        {
            var competition = Competition.Create("Liga", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
            var season = competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
            _club.AddTeam(_home.Id, Now);
            _match = Match.Schedule(season.Id, 2, _home.Id, _away.Id, Now.AddDays(-2), null, null);
            _match.RecordResult(2, 1, Now.AddDays(-2).AddHours(2));
            _squad = Squad.Open(_home.Id, season.Id, Now);
            var forward = _squad.AddPlayer("Pelayo Fernández", Position.Forward, null, null, Now);
            var coachId = Guid.NewGuid();
            _squad.AddStaff(coachId, StaffRole.HeadCoach, Now);
            _line = PlayerMatchPerformance.Record(_squad, forward, _match, SquadEditor.Coach(coachId),
                new(true, 90, 1, 1, 3, 2, 0, 3, 1, 0, 1, false, null), Now);
            _manager = new Account(ClubId: _club.Id);
        }

        public MatchPassRequest Ask(Guid requesterUserId, bool sheet = true, bool video = false) =>
            MatchPassRequest.Create(_squad.Id, _home.Id, _match.Id, _club.Id, requesterUserId, "Quien pide", sheet, video, null, Now);

        public Task Approve(MatchPassRequest request, bool sheet) => new ApprovePassRequestHandler(
                _manager, Clubs(), PlayerStore(), CoachStore(),
                Fake<ISquadStore>((nameof(ISquadStore.GetByIdAsync), _ => Task.FromResult<Squad?>(_squad))),
                Requests(request), Matches(), Teams(), Fake<IMatchVideoStore>(), Fake<IMatchPassStore>(), Fake<IMatchPassPriceStore>(), AlertStore(),
                Fake<IPerformanceStore>((nameof(IPerformanceStore.GetBySquadAndMatchAsync), _ => Task.FromResult<IReadOnlyList<PlayerMatchPerformance>>([_line]))),
                Fake<IClubPayoutAccountStore>(), Options.Create(new PassOptions()), Fake<IUnitOfWork>(), TimeProvider.System)
            .Handle(new ApprovePassRequestCommand(request.Id, sheet, false, false, 0), default);

        public Task Reject(MatchPassRequest request) => new RejectPassRequestHandler(
                _manager, Clubs(), PlayerStore(), CoachStore(), Requests(request), Matches(), Teams(), Fake<IMatchVideoStore>(),
                Fake<IMatchPassStore>(), Fake<IMatchPassPriceStore>(), AlertStore(), Options.Create(new PassOptions()), Fake<IUnitOfWork>(),
                TimeProvider.System)
            .Handle(new RejectPassRequestCommand(request.Id), default);

        private IClubStore Clubs() => Fake<IClubStore>((nameof(IClubStore.GetByUserIdAsync), args =>
            Task.FromResult((Guid)args[0]! == _manager.UserId ? _club : OtherClubs.FirstOrDefault(c => c.UserId == (Guid)args[0]!))));

        private IPlayerStore PlayerStore() => Fake<IPlayerStore>((nameof(IPlayerStore.GetByUserIdAsync), args =>
            Task.FromResult(Players.FirstOrDefault(p => p.UserId == (Guid)args[0]!))));

        private ICoachStore CoachStore() => Fake<ICoachStore>((nameof(ICoachStore.GetByUserIdAsync), args =>
            Task.FromResult(Coaches.FirstOrDefault(c => c.UserId == (Guid)args[0]!))));

        private static IMatchPassRequestStore Requests(MatchPassRequest request) => Fake<IMatchPassRequestStore>(
            (nameof(IMatchPassRequestStore.GetByIdAsync), _ => Task.FromResult<MatchPassRequest?>(request)));

        private IMatchStore Matches() => Fake<IMatchStore>(
            (nameof(IMatchStore.GetByIdAsync), _ => Task.FromResult<Match?>(_match)),
            (nameof(IMatchStore.GetByIdsAsync), _ => Task.FromResult<IReadOnlyList<Match>>([_match])));

        private ITeamStore Teams() => Fake<ITeamStore>((nameof(ITeamStore.GetByIdsAsync), _ => Task.FromResult<IReadOnlyList<Team>>([_home, _away])));

        private IAlertStore AlertStore() => Fake<IAlertStore>((nameof(IAlertStore.Add), args => Run(() => Alerts.Add((Alert)args[0]!))));
    }

    private sealed class FollowStoreFake : IFollowStore
    {
        public List<Follow> Items { get; } = [];

        public Task<Follow?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(f => f.Id == id));

        public Task<IReadOnlyList<Follow>> GetByOwnerAsync(FollowOwner owner, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Follow>>(Items.Where(f => f.IsOwnedBy(owner)).ToList());

        public void Add(Follow follow) => Items.Add(follow);

        public void Remove(Follow follow) => Items.Remove(follow);
    }

    private sealed class ExerciseStoreFake : IExerciseStore
    {
        public List<Exercise> Items { get; } = [];

        public Task<Exercise?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(e => e.Id == id));

        public Task<IReadOnlyList<Exercise>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Exercise>>(Items.Where(e => ids.Contains(e.Id)).ToList());

        public Task<IReadOnlyList<Exercise>> GetBySquadAsync(Guid squadId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Exercise>>(Items.Where(e => e.SquadId == squadId).ToList());

        public Task<IReadOnlyList<Exercise>> GetByCoachAsync(Guid coachId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Exercise>>(Items.Where(e => e.CoachId == coachId).ToList());

        public void Add(Exercise exercise) => Items.Add(exercise);

        public Task RemoveAsync(Exercise exercise, CancellationToken cancellationToken = default)
        {
            Items.Remove(exercise);
            return Task.CompletedTask;
        }
    }

    private sealed class PlannedStoreFake : IPlannedSessionStore
    {
        public List<PlannedSession> Items { get; } = [];

        public Task<PlannedSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(s => s.Id == id));

        public Task<IReadOnlyList<PlannedSession>> GetByCoachAsync(Guid coachId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PlannedSession>>(Items.Where(s => s.CoachId == coachId && s.StartsAt >= from && s.StartsAt < to).ToList());

        public void Add(PlannedSession session) => Items.Add(session);

        public void Remove(PlannedSession session) => Items.Remove(session);
    }

    // Lo que no se configura devuelve vacío (listas vacías, null o el valor por defecto): solo importa lo que la prueba dice.
    private static T Fake<T>(params (string Method, Func<object?[], object?> Call)[] calls) where T : class
    {
        var fake = DispatchProxy.Create<T, FakeProxy>();
        foreach (var (method, call) in calls)
            ((FakeProxy)(object)fake).Calls[method] = call;
        return fake;
    }

    public class FakeProxy : DispatchProxy
    {
        public Dictionary<string, Func<object?[], object?>> Calls { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (Calls.TryGetValue(targetMethod!.Name, out var call)) return call(args ?? []);

            var type = targetMethod.ReturnType;
            if (type == typeof(Task)) return Task.CompletedTask;
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Task<>))
                return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;

            var inner = type.GetGenericArguments()[0];
            object? value = inner.IsGenericType && inner.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)
                ? Array.CreateInstance(inner.GetGenericArguments()[0], 0)
                : inner.IsGenericType && inner.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)
                    ? Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(inner.GetGenericArguments()))
                    : inner.IsValueType ? Activator.CreateInstance(inner) : null;
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [value]);
        }
    }
}
