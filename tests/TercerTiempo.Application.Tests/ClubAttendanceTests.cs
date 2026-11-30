using System.Text;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Attendance;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Tests;

// Taquilla: la cuenta de club, con su licencia vigente, apunta cuánta gente vino a cada partido de sus equipos y qué entradas
// vendió; nadie más la ve.
public class ClubAttendanceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task The_club_records_a_started_match_of_its_team_with_each_ticket_type()
    {
        var f = new Fixture();

        var row = await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 230,
            [new("General", 500, 120), new("Socios", 300, 50)], "  Día de lluvia "), default);

        Assert.Equal((f.Team.Id, true, true, true), (row.TeamId, row.IsHome, row.Started, row.Recorded));
        Assert.Equal((230, 170, 75_000L), (row.Spectators, row.TicketsSold, row.RevenueCents));
        Assert.Equal([("General", 500, 120, 60_000L), ("Socios", 300, 50, 15_000L)], row.Tickets.Select(t => (t.Name, t.PriceCents, t.Sold, t.AmountCents)));
        Assert.Equal("Día de lluvia", row.Notes);
        var saved = Assert.Single(f.Attendances.Items);
        Assert.Equal((f.Club.Id, f.Team.Id, f.Played.Id), (saved.ClubId, saved.TeamId, saved.MatchId));
        Assert.Equal(1, f.Saves);
    }

    [Fact]
    public async Task Recording_it_again_replaces_its_lines()
    {
        var f = new Fixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 230, [new("General", 500, 120), new("Socios", 300, 50)], null), default);
        var first = f.Attendances.Items.Single();

        var row = await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 15, [new("Invitaciones", 0, 10)], null), default);

        Assert.Same(first, Assert.Single(f.Attendances.Items));
        Assert.Equal([("Invitaciones", 0, 10)], row.Tickets.Select(t => (t.Name, t.PriceCents, t.Sold)));
        Assert.Equal((15, 10, 0L), (row.Spectators, row.TicketsSold, row.RevenueCents));
        Assert.Equal(["Invitaciones"], first.Tickets.Select(t => t.Name));
        Assert.Equal(2, f.Saves);
    }

    [Fact]
    public async Task Two_ticket_types_with_the_same_name_are_refused_whatever_the_case()
    {
        var f = new Fixture();

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 100, [new("General", 500, 80), new(" general ", 400, 20)], null), default));

        Assert.Equal(ErrorCode.AttendanceDuplicateTicket, error.Code);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task Only_a_match_that_has_started_and_is_not_cancelled_takes_its_attendance()
    {
        var f = new Fixture();

        var future = await Assert.ThrowsAsync<ConflictException>(() => f.Record(f.ClubUser).Handle(new(f.Upcoming.Id, null, 100, [], null), default));
        var cancelled = await Assert.ThrowsAsync<ConflictException>(() => f.Record(f.ClubUser).Handle(new(f.Cancelled.Id, null, 100, [], null), default));

        Assert.Equal(ErrorCode.AttendanceMatchNotStarted, future.Code);
        Assert.Equal(ErrorCode.AttendanceMatchNotStarted, cancelled.Code);
        Assert.Equal(0, f.Saves);

        // Empezado y aún sin resultado: ya se puede apuntar.
        var live = await f.Record(f.ClubUser).Handle(new(f.Live.Id, null, 80, [], null), default);
        Assert.Equal((true, true, 80), (live.Started, live.Recorded, live.Spectators));
    }

    [Fact]
    public async Task A_match_or_team_of_another_club_is_refused()
    {
        var f = new Fixture();

        var foreign = await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(f.ClubUser).Handle(new(f.Foreign.Id, null, 100, [], null), default));
        var rivalSide = await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(f.ClubUser).Handle(new(f.Played.Id, f.Rival.Id, 100, [], null), default));
        var rivalList = await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.ClubUser).Handle(new(f.Rival.Id), default));
        var foreignDelete = await Assert.ThrowsAsync<ForbiddenException>(() => f.Delete(f.ClubUser).Handle(new(f.Foreign.Id, null), default));

        Assert.All(new[] { foreign, rivalSide, rivalList, foreignDelete }, e => Assert.Equal(ErrorCode.ClubTeamNotLinked, e.Code));
        Assert.Empty(f.Attendances.Items);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task Only_a_club_account_uses_the_ticket_office()
    {
        var f = new Fixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 230, [new("General", 500, 120)], null), default);
        ICurrentUser[] others =
        [
            new User(Guid.NewGuid(), CoachId: Guid.NewGuid(), Type: AccountType.Coach),
            new User(Guid.NewGuid(), PlayerId: Guid.NewGuid(), Type: AccountType.Player),
            new User(Guid.NewGuid(), Admin: true),
        ];

        foreach (var user in others)
        {
            var errors = new[]
            {
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(user).Handle(new(f.Played.Id, null, 1, [], null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Delete(user).Handle(new(f.Played.Id, null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(user).Handle(new(null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Export(user).Handle(new(null, false), default)),
            };
            Assert.All(errors, e => Assert.Equal(ErrorCode.AuthClubAccountRequired, e.Code));
        }

        Assert.Equal(230, Assert.Single(f.Attendances.Items).Spectators);
        Assert.Equal(1, f.Saves);
    }

    [Fact]
    public async Task Without_the_club_licence_it_cannot_be_seen_recorded_deleted_or_exported_but_what_was_recorded_is_kept()
    {
        var f = new Fixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 230, [new("General", 500, 120)], null), default);
        f.Licensed = false;

        var errors = new[]
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.ClubUser).Handle(new(null), default)),
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 1, [], null), default)),
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Delete(f.ClubUser).Handle(new(f.Played.Id, null), default)),
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Export(f.ClubUser).Handle(new(null, false), default)),
        };

        Assert.All(errors, e => Assert.Equal(ErrorCode.AttendanceLicenseRequired, e.Code));
        Assert.Equal(230, Assert.Single(f.Attendances.Items).Spectators);
        Assert.Equal(1, f.Saves);

        // Al renovarla vuelve a estar todo.
        f.Licensed = true;
        Assert.True((await f.Get(f.ClubUser).Handle(new(null), default)).Matches.Single(m => m.MatchId == f.Played.Id).Recorded);
    }

    [Fact]
    public async Task The_season_lists_every_match_of_the_club_with_what_was_recorded_and_the_last_prices()
    {
        var f = new Fixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 230, [new("General", 500, 120), new("Socios", 300, 50)], null), default);

        var season = await f.Get(f.ClubUser).Handle(new(null), default);

        // Del más reciente al más antiguo y sin el cancelado.
        Assert.Equal([f.Upcoming.Id, f.Live.Id, f.Played.Id, f.Away.Id], season.Matches.Select(m => m.MatchId));
        Assert.Equal([false, false, true, false], season.Matches.Select(m => m.Recorded));
        Assert.Equal([true, true, true, false], season.Matches.Select(m => m.IsHome));
        Assert.Equal([false, true, true, true], season.Matches.Select(m => m.Started));
        var played = season.Matches.Single(m => m.MatchId == f.Played.Id);
        Assert.Equal((230, 170, 75_000L), (played.Spectators, played.TicketsSold, played.RevenueCents));
        Assert.All(season.Matches.Where(m => !m.Recorded), m => Assert.Equal(((int?)null, 0, 0L), (m.Spectators, m.TicketsSold, m.RevenueCents)));
        // Los precios de la última taquilla, para proponerlos en la siguiente, con las vendidas a cero.
        Assert.Equal([("General", 500, 0, 0L), ("Socios", 300, 0, 0L)], season.LastTickets.Select(t => (t.Name, t.PriceCents, t.Sold, t.AmountCents)));
        Assert.Equal([f.Team.Id], season.Teams.Select(t => t.TeamId));
        Assert.Equal("EUR", season.Currency);
    }

    [Fact]
    public async Task Deleting_the_attendance_leaves_the_match_unrecorded()
    {
        var f = new Fixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 230, [new("General", 500, 120)], null), default);

        var row = await f.Delete(f.ClubUser).Handle(new(f.Played.Id, null), default);

        Assert.Equal((false, (int?)null, 0, 0L), (row.Recorded, row.Spectators, row.TicketsSold, row.RevenueCents));
        Assert.Empty(f.Attendances.Items);
        Assert.Equal(2, f.Saves);
        Assert.False((await f.Get(f.ClubUser).Handle(new(null), default)).Matches.Single(m => m.MatchId == f.Played.Id).Recorded);

        // Sin taquilla apuntada no hay nada que borrar ni que guardar.
        await f.Delete(f.ClubUser).Handle(new(f.Played.Id, null), default);
        Assert.Equal(2, f.Saves);
    }

    [Fact]
    public async Task The_export_is_a_spreadsheet_for_a_spanish_excel_with_a_line_per_ticket_and_a_total()
    {
        var f = new Fixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, null, 230, [new("General", 500, 120), new("Socios", 300, 50)], "Lluvia; poca gente"), default);
        await f.Record(f.ClubUser).Handle(new(f.Away.Id, null, 40, [new("Visitantes", 700, 30)], null), default);

        var export = await f.Export(f.ClubUser).Handle(new(null, false), default);

        Assert.Equal(Encoding.UTF8.GetPreamble(), export.Content[..3]);
        Assert.Equal("Taquilla del club temporada.csv", export.FileName);
        var lines = Lines(export);
        Assert.Equal("Fecha;Jornada;Equipo;Local;Visitante;Resultado;En casa;Asistentes;Tipo de entrada;Precio (€);Vendidas;Importe (€);Notas", lines[0]);
        // Del más antiguo al más reciente: el de fuera (jornada 1) y luego el de casa (jornada 2), una línea por tipo de entrada.
        Assert.Equal(3, lines.Count(l => l.Length > 0 && !l.StartsWith("Fecha") && !l.StartsWith("Total")));
        Assert.EndsWith(";1;CD Vallobín;Real Titánico;CD Vallobín;1-0;No;40;Visitantes;7,00;30;210,00;", lines[1]);
        Assert.EndsWith(";2;CD Vallobín;CD Vallobín;Real Titánico;2-1;Sí;230;General;5,00;120;600,00;\"Lluvia; poca gente\"", lines[2]);
        Assert.EndsWith(";2;CD Vallobín;CD Vallobín;Real Titánico;2-1;Sí;230;Socios;3,00;50;150,00;\"Lluvia; poca gente\"", lines[3]);
        Assert.Equal("Total;;;;;;2 partidos;270;;;200;960,00;", lines[^1]);

        var homeOnly = Lines(await f.Export(f.ClubUser).Handle(new(f.Team.Id, true), default));
        Assert.Equal("Total;;;;;;1 partido;230;;;170;750,00;", homeOnly[^1]);
        Assert.Equal("Taquilla CD Vallobín temporada.csv", (await f.Export(f.ClubUser).Handle(new(f.Team.Id, true), default)).FileName);
    }

    private static List<string> Lines(AttendanceExportDto export) =>
        Encoding.UTF8.GetString(export.Content, 3, export.Content.Length - 3)
            .Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where((l, i) => l.Length > 0 || i == 0)
            .ToList();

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
        public Club RivalClub { get; } = Club.Register(Guid.NewGuid(), "Real Titánico", Now);
        public Team Team { get; } = Team.Create("CD Vallobín", "VAL", null);
        public Team Rival { get; } = Team.Create("Real Titánico", "TIT", null);
        public Team Third { get; } = Team.Create("UD Llanera", "LLA", null);
        public Competition Competition { get; } = Competition.Create("Liga", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
        public Match Away { get; }
        public Match Played { get; }
        public Match Live { get; }
        public Match Upcoming { get; }
        public Match Cancelled { get; }
        public Match Foreign { get; }
        public MemoryAttendances Attendances { get; } = new();
        public User ClubUser => new(Club.UserId, ClubId: Club.Id, Type: AccountType.Club);
        public int Saves { get; private set; }
        public bool Licensed { get; set; } = true;
        private readonly List<Match> _matches = [];

        public Fixture()
        {
            var season = Competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
            Competition.MarkCurrent(season.Id);
            Club.AddTeam(Team.Id, Now);
            RivalClub.AddTeam(Rival.Id, Now);

            Away = Match.Schedule(season.Id, 1, Rival.Id, Team.Id, Now.AddDays(-9), null, null);
            Away.RecordResult(1, 0, Now.AddDays(-9).AddHours(2));
            Played = Match.Schedule(season.Id, 2, Team.Id, Rival.Id, Now.AddDays(-2), null, null);
            Played.RecordResult(2, 1, Now.AddDays(-2).AddHours(2));
            Live = Match.Schedule(season.Id, 3, Team.Id, Third.Id, Now.AddMinutes(-30), null, null);
            Upcoming = Match.Schedule(season.Id, 4, Team.Id, Rival.Id, Now.AddDays(5), null, null);
            Cancelled = Match.Schedule(season.Id, 5, Team.Id, Third.Id, Now.AddDays(-5), null, null);
            Cancelled.Cancel();
            Foreign = Match.Schedule(season.Id, 2, Rival.Id, Third.Id, Now.AddDays(-2), null, null);
            Foreign.RecordResult(0, 0, Now.AddDays(-2).AddHours(2));
            _matches.AddRange([Away, Played, Live, Upcoming, Cancelled, Foreign]);
        }

        private IClubStore Clubs => TestStub.Of<IClubStore>((method, args) => method switch
        {
            nameof(IClubStore.GetByUserIdAsync) => Task.FromResult(new[] { Club, RivalClub }.FirstOrDefault(c => c.UserId == (Guid)args![0]!)),
            nameof(IClubStore.GetByIdAsync) => Task.FromResult(new[] { Club, RivalClub }.FirstOrDefault(c => c.Id == (Guid)args![0]!)),
            _ => throw new NotSupportedException(method),
        });
        private ITeamStore Teams => TestStub.Of<ITeamStore>((method, args) => method switch
        {
            nameof(ITeamStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Team>>(
                new[] { Team, Rival, Third }.Where(t => ((IEnumerable<Guid>)args![0]!).Contains(t.Id)).ToList()),
            _ => throw new NotSupportedException(method),
        });
        private IMatchStore Matches => TestStub.Of<IMatchStore>((method, args) => method switch
        {
            nameof(IMatchStore.GetByIdAsync) => Task.FromResult(_matches.FirstOrDefault(m => m.Id == (Guid)args![0]!)),
            nameof(IMatchStore.GetTeamMatchesAsync) => Task.FromResult<IReadOnlyList<Match>>(
                _matches.Where(m => m.SeasonId == (Guid)args![0]! && m.Involves((Guid)args[1]!)).ToList()),
            _ => throw new NotSupportedException(method),
        });
        private ICompetitionStore Competitions => TestStub.Of<ICompetitionStore>((method, _) => method switch
        {
            nameof(ICompetitionStore.GetByTeamAsync) => Task.FromResult<Competition?>(Competition),
            _ => throw new NotSupportedException(method),
        });
        private IUnitOfWork Unit => TestStub.Of<IUnitOfWork>((_, _) => Task.FromResult(++Saves));
        // Con licencia, la prueba recién empezada; sin ella, una prueba que acabó hace un mes.
        private ILicenseGate Licenses => TestStub.Of<ILicenseGate>((method, args) => method == nameof(ILicenseGate.EnsureForClubAsync)
            ? Task.FromResult(AccountLicense.StartForClub(((Club)args![0]!).Id, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(Licensed ? 0 : -60), 30, Now))
            : throw new NotSupportedException(method));

        public RecordMatchAttendanceHandler Record(ICurrentUser user) => new(user, Clubs, Licenses, Teams, Matches, Attendances, Unit, TimeProvider.System);

        public DeleteMatchAttendanceHandler Delete(ICurrentUser user) => new(user, Clubs, Licenses, Teams, Matches, Attendances, Unit, TimeProvider.System);

        public GetClubAttendanceHandler Get(ICurrentUser user) =>
            new(user, Clubs, Licenses, Teams, Matches, Competitions, new NoSeasons(), Attendances, TimeProvider.System);

        public ExportClubAttendanceHandler Export(ICurrentUser user) => new(Get(user));
    }

    private sealed class MemoryAttendances : IMatchAttendanceStore
    {
        public List<MatchAttendance> Items { get; } = [];

        public Task<MatchAttendance?> GetAsync(Guid clubId, Guid matchId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(a => a.ClubId == clubId && a.MatchId == matchId));

        public Task<IReadOnlyList<MatchAttendance>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MatchAttendance>>(Items.Where(a => a.ClubId == clubId).ToList());

        public void Add(MatchAttendance attendance) => Items.Add(attendance);

        public void Remove(MatchAttendance attendance) => Items.Remove(attendance);
    }
}
