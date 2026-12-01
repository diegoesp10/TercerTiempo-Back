using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Trainings;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Trainings;

namespace TercerTiempo.Application.Tests;

// Agenda del club: la cuenta de club, con su licencia vigente, ve juntas las agendas de las plantillas de todos sus equipos.
public class ClubAgendaTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly DateOnly From = DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-3);
    private static readonly DateOnly To = From.AddDays(30);

    [Fact]
    public async Task The_club_sees_every_squad_of_its_teams_together_and_in_order()
    {
        var f = new Fixture();

        var agenda = await f.Handler(f.ClubUser).Handle(new(From, To), default);

        Assert.Equal([f.First.Id, f.Filial.Id, f.Third.Id], agenda.Teams.Select(t => t.TeamId));
        Assert.Equal([f.FirstSquad, f.FilialSquad, (Guid?)null], agenda.Teams.Select(t => t.SquadId));
        Assert.Equal(["VAL", "VAL B", "VAL C"], agenda.Teams.Select(t => t.TeamShortName));
        // Por fecha; a la misma hora, el entrenamiento antes que el partido y el primer equipo antes que el filial.
        Assert.Equal(
            [(f.Filial.Id, SquadEventKind.Training), (f.First.Id, SquadEventKind.Training), (f.Filial.Id, SquadEventKind.Training), (f.First.Id, SquadEventKind.Match), (f.Filial.Id, SquadEventKind.Match)],
            agenda.Items.Select(i => (i.TeamId, i.Event.Kind)));
        Assert.All(agenda.Items, i => Assert.Equal(i.TeamId == f.First.Id ? f.FirstSquad : f.FilialSquad, i.SquadId));
        // Cada plantilla se pide con las fechas de la consulta; el equipo sin plantilla abierta no tiene agenda.
        Assert.Equal([(f.FirstSquad, From, To), (f.FilialSquad, From, To)], f.Asked);
    }

    [Fact]
    public async Task One_team_of_the_club_can_be_seen_alone_but_never_a_team_of_another_club()
    {
        var f = new Fixture();

        var filial = await f.Handler(f.ClubUser).Handle(new(From, To, f.Filial.Id), default);
        var foreign = await Assert.ThrowsAsync<ForbiddenException>(() => f.Handler(f.ClubUser).Handle(new(From, To, Guid.NewGuid()), default));

        Assert.All(filial.Items, i => Assert.Equal(f.Filial.Id, i.TeamId));
        Assert.Equal(3, filial.Items.Count);
        Assert.Equal(3, filial.Teams.Count);
        Assert.Equal(ErrorCode.ClubTeamNotLinked, foreign.Code);
        Assert.Equal([(f.FilialSquad, From, To)], f.Asked);
    }

    [Fact]
    public async Task Only_a_club_account_with_its_licence_in_force_sees_it()
    {
        var f = new Fixture();
        ICurrentUser[] others =
        [
            new User(Guid.NewGuid(), Type: AccountType.Coach, CoachId: Guid.NewGuid()),
            new User(Guid.NewGuid(), Type: AccountType.Player, PlayerId: Guid.NewGuid()),
            new User(Guid.NewGuid(), Admin: true),
        ];

        foreach (var user in others)
            Assert.Equal(ErrorCode.AuthClubAccountRequired, (await Assert.ThrowsAsync<ForbiddenException>(() => f.Handler(user).Handle(new(From, To), default))).Code);

        f.Licensed = false;
        var expired = await Assert.ThrowsAsync<ForbiddenException>(() => f.Handler(f.ClubUser).Handle(new(From, To), default));

        Assert.Equal(ErrorCode.ClubAgendaLicenseRequired, expired.Code);
        Assert.Empty(f.Asked);
    }

    [Fact]
    public async Task At_most_120_days_per_request()
    {
        var f = new Fixture();

        var error = await Assert.ThrowsAsync<DomainException>(() => f.Handler(f.ClubUser).Handle(new(From, From.AddDays(120)), default));

        Assert.Equal(ErrorCode.CommonOutOfRange, error.Code);
        Assert.Empty(f.Asked);
    }

    private sealed record User(
        Guid? UserId, Guid? ClubId = null, Guid? CoachId = null, Guid? PlayerId = null, AccountType? Type = null, bool Admin = false) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public AccountType? AccountType => Type;
        public bool IsAdmin => Admin;
    }

    private sealed class Fixture
    {
        public Club Club { get; } = Club.Register(Guid.NewGuid(), "CD Vallobín", Now);
        public Team First { get; } = Team.Create("CD Vallobín", "VAL", null);
        public Team Filial { get; } = Team.Create("CD Vallobín ‘B’", "VAL B", null);
        public Team Third { get; } = Team.Create("CD Vallobín ‘C’", "VAL C", null);
        public Guid FirstSquad { get; } = Guid.NewGuid();
        public Guid FilialSquad { get; } = Guid.NewGuid();
        public User ClubUser => new(Club.UserId, ClubId: Club.Id, Type: AccountType.Club);
        public bool Licensed { get; set; } = true;
        public List<(Guid SquadId, DateOnly From, DateOnly To)> Asked { get; } = [];
        private readonly Competition _league = Competition.Create("Liga", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
        private readonly Season _season;

        public Fixture()
        {
            _season = _league.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
            _league.MarkCurrent(_season.Id);
            Club.AddTeam(First.Id, Now.AddDays(-30));
            Club.AddTeam(Filial.Id, Now.AddDays(-20));
            Club.AddTeam(Third.Id, Now.AddDays(-10));
        }

        public GetClubAgendaHandler Handler(ICurrentUser user) =>
            new(user, Clubs, Teams, Competitions, Squads, new NoSeasons(), Licenses, new SquadAgendas(this), TimeProvider.System);

        private IClubStore Clubs => TestStub.Of<IClubStore>((method, args) => method switch
        {
            nameof(IClubStore.GetByUserIdAsync) => Task.FromResult(Club.UserId == (Guid)args![0]! ? Club : null),
            _ => throw new NotSupportedException(method),
        });
        private ITeamStore Teams => TestStub.Of<ITeamStore>((method, args) => method switch
        {
            nameof(ITeamStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Team>>(
                new[] { First, Filial, Third }.Where(t => ((IEnumerable<Guid>)args![0]!).Contains(t.Id)).ToList()),
            _ => throw new NotSupportedException(method),
        });
        private ICompetitionStore Competitions => TestStub.Of<ICompetitionStore>((method, args) => method switch
        {
            nameof(ICompetitionStore.GetByTeamsAsync) => Task.FromResult<IReadOnlyDictionary<Guid, Competition>>(
                ((IEnumerable<Guid>)args![0]!).ToDictionary(id => id, _ => _league)),
            _ => throw new NotSupportedException(method),
        });
        // El tercer equipo aún no tiene plantilla; la del primero tiene también una de otra temporada, que no cuenta.
        private ISquadStore Squads => TestStub.Of<ISquadStore>((method, _) => method switch
        {
            nameof(ISquadStore.GetRefsAsync) => Task.FromResult<IReadOnlyList<SquadRef>>(
            [
                new(Guid.NewGuid(), First.Id, Guid.NewGuid(), SquadVisibility.Private),
                new(FirstSquad, First.Id, _season.Id, SquadVisibility.Private),
                new(FilialSquad, Filial.Id, _season.Id, SquadVisibility.Private),
            ]),
            _ => throw new NotSupportedException(method),
        });
        private ILicenseGate Licenses => TestStub.Of<ILicenseGate>((method, args) => method == nameof(ILicenseGate.EnsureForClubAsync)
            ? Task.FromResult(AccountLicense.StartForClub(((Club)args![0]!).Id, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(Licensed ? 0 : -60), 30, Now))
            : throw new NotSupportedException(method));

        // La agenda de cada plantilla: dos días con entrenamiento y partido a la misma hora en ambos equipos.
        private sealed class SquadAgendas(Fixture fixture) : IQueryHandler<GetSquadAgendaQuery, IReadOnlyList<SquadAgendaItemDto>>
        {
            public Task<IReadOnlyList<SquadAgendaItemDto>> Handle(GetSquadAgendaQuery query, CancellationToken cancellationToken)
            {
                fixture.Asked.Add((query.SquadId, query.From, query.To));
                var day = Now.Date.AddDays(1);
                IReadOnlyList<SquadAgendaItemDto> items = query.SquadId == fixture.FirstSquad
                    ? [Event(SquadEventKind.Training, day.AddHours(19)), Event(SquadEventKind.Match, day.AddDays(3).AddHours(12))]
                    : [Event(SquadEventKind.Training, day.AddHours(18)), Event(SquadEventKind.Training, day.AddHours(20)), Event(SquadEventKind.Match, day.AddDays(3).AddHours(12))];
                return Task.FromResult(items);
            }

            private static SquadAgendaItemDto Event(SquadEventKind kind, DateTime at) => new(kind, new DateTimeOffset(at, TimeSpan.Zero), false, null, null, null);
        }
    }
}
