using System.Text;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Attendance;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Seasons;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Tests;

// Taquilla: la cuenta de club, con su licencia vigente, apunta cuánta gente vino a cada partido en casa de sus equipos y qué
// entradas vendió; fuera no hay taquilla y nadie más la ve.
public class ClubAttendanceTests
{
    [Fact]
    public async Task The_club_records_a_home_match_by_hand_with_each_ticket_type_and_the_people_without_one()
    {
        var f = new AttendanceFixture();

        var row = await f.Record(f.ClubUser).Handle(new(f.Played.Id, 60,
            [new(null, "General", 500, 120), new(null, "Socios", 300, 50)], "  Día de lluvia ", null), default);

        Assert.Equal((f.Team.Id, true, true, false), (row.TeamId, row.Started, row.Recorded, row.IsOpen));
        Assert.Equal((230, 60, 170, 75_000L), (row.Spectators, row.FreeEntries, row.TicketsSold, row.RevenueCents));
        Assert.Equal([("General", 500, 120, 60_000L), ("Socios", 300, 50, 15_000L)], row.Tickets.Select(t => (t.Name, t.PriceCents, t.Sold, t.AmountCents)));
        Assert.Equal("Día de lluvia", row.Notes);
        var saved = Assert.Single(f.Attendances.Items);
        Assert.Equal((f.Club.Id, f.Team.Id, f.Played.Id), (saved.ClubId, saved.TeamId, saved.MatchId));
        Assert.True(saved.IsRecorded);
        Assert.Null(saved.OpenedAt);
        Assert.Equal(1, f.Saves);
    }

    [Fact]
    public async Task Recording_it_again_replaces_its_lines()
    {
        var f = new AttendanceFixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, 60, [new(null, "General", 500, 120), new(null, "Socios", 300, 50)], null, null), default);
        var first = f.Attendances.Items.Single();

        var row = await f.Record(f.ClubUser).Handle(new(f.Played.Id, 5, [new(null, "Invitaciones", 0, 10)], null, null), default);

        Assert.Same(first, Assert.Single(f.Attendances.Items));
        Assert.Equal([("Invitaciones", 0, 10)], row.Tickets.Select(t => (t.Name, t.PriceCents, t.Sold)));
        Assert.Equal((15, 5, 10, 0L), (row.Spectators, row.FreeEntries, row.TicketsSold, row.RevenueCents));
        Assert.Equal(["Invitaciones"], first.Tickets.Select(t => t.Name));
        Assert.Equal(2, f.Saves);
    }

    [Fact]
    public async Task Two_ticket_types_with_the_same_name_are_refused_whatever_the_case()
    {
        var f = new AttendanceFixture();

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            f.Record(f.ClubUser).Handle(new(f.Played.Id, 0, [new(null, "General", 500, 80), new(null, " general ", 400, 20)], null, null), default));

        Assert.Equal(ErrorCode.AttendanceDuplicateTicket, error.Code);
        Assert.Empty(f.Attendances.Items);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task It_is_recorded_from_the_match_day_on_and_never_for_a_cancelled_match()
    {
        var f = new AttendanceFixture();

        var future = await Assert.ThrowsAsync<ConflictException>(() => f.Record(f.ClubUser).Handle(new(f.Upcoming.Id, 100, [], null, null), default));
        var cancelled = await Assert.ThrowsAsync<ConflictException>(() => f.Record(f.ClubUser).Handle(new(f.Cancelled.Id, 100, [], null, null), default));

        Assert.Equal(ErrorCode.AttendanceMatchNotStarted, future.Code);
        Assert.Equal(ErrorCode.AttendanceMatchNotStarted, cancelled.Code);
        Assert.Equal(0, f.Saves);

        // El día del partido, aunque todavía no haya empezado: la gente entra antes del saque.
        var today = await f.Record(f.ClubUser).Handle(new(f.Today.Id, 80, [], null, null), default);
        Assert.Equal((false, true, 80), (today.Started, today.Recorded, today.Spectators));
    }

    [Fact]
    public async Task An_away_match_has_no_ticket_office()
    {
        var f = new AttendanceFixture();

        var record = await Assert.ThrowsAsync<ConflictException>(() => f.Record(f.ClubUser).Handle(new(f.Away.Id, 40, [], null, null), default));
        var delete = await Assert.ThrowsAsync<ConflictException>(() => f.Delete(f.ClubUser).Handle(new(f.Away.Id), default));

        Assert.All(new[] { record, delete }, e => Assert.Equal(ErrorCode.AttendanceAwayMatch, e.Code));
        Assert.DoesNotContain((await f.Get(f.ClubUser).Handle(new(null), default)).Matches, m => m.MatchId == f.Away.Id);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task A_match_or_team_of_another_club_is_refused()
    {
        var f = new AttendanceFixture();

        var foreign = await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(f.ClubUser).Handle(new(f.Foreign.Id, 100, [], null, null), default));
        var rivalList = await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.ClubUser).Handle(new(f.Rival.Id), default));
        var foreignDelete = await Assert.ThrowsAsync<ForbiddenException>(() => f.Delete(f.ClubUser).Handle(new(f.Foreign.Id), default));

        Assert.All(new[] { foreign, rivalList, foreignDelete }, e => Assert.Equal(ErrorCode.ClubTeamNotLinked, e.Code));
        Assert.Empty(f.Attendances.Items);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task Only_a_club_account_uses_the_ticket_office()
    {
        var f = new AttendanceFixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, 110, [new(null, "General", 500, 120)], null, null), default);
        ICurrentUser[] others =
        [
            new AttendanceUser(Guid.NewGuid(), CoachId: Guid.NewGuid(), Type: AccountType.Coach),
            new AttendanceUser(Guid.NewGuid(), PlayerId: Guid.NewGuid(), Type: AccountType.Player),
            new AttendanceUser(Guid.NewGuid(), Admin: true),
        ];

        foreach (var user in others)
        {
            var errors = new[]
            {
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(user).Handle(new(f.Played.Id, 1, [], null, null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Delete(user).Handle(new(f.Played.Id), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(user).Handle(new(null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Export(user).Handle(new(null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.BoxOffice(user).Handle(new(new BoxOfficeKey.OfClub(f.Today.Id), null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.Open(user).Handle(new(new BoxOfficeKey.OfClub(f.Today.Id), null, null), default)),
                await Assert.ThrowsAsync<ForbiddenException>(() => f.CreateLink(user).Handle(new(f.Today.Id), default)),
            };
            Assert.All(errors, e => Assert.Equal(ErrorCode.AuthClubAccountRequired, e.Code));
        }

        Assert.Equal(230, f.Attendances.Items.Single().Tickets.Sum(t => t.Sold) + f.Attendances.Items.Single().FreeEntries);
        Assert.Equal(1, f.Saves);
    }

    [Fact]
    public async Task Without_the_club_licence_it_cannot_be_seen_recorded_deleted_or_exported_but_what_was_recorded_is_kept()
    {
        var f = new AttendanceFixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, 110, [new(null, "General", 500, 120)], null, null), default);
        f.Licensed = false;

        var errors = new[]
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.ClubUser).Handle(new(null), default)),
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Record(f.ClubUser).Handle(new(f.Played.Id, 1, [], null, null), default)),
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Delete(f.ClubUser).Handle(new(f.Played.Id), default)),
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Export(f.ClubUser).Handle(new(null), default)),
            await Assert.ThrowsAsync<ForbiddenException>(() => f.Open(f.ClubUser).Handle(new(new BoxOfficeKey.OfClub(f.Today.Id), null, null), default)),
        };

        Assert.All(errors, e => Assert.Equal(ErrorCode.AttendanceLicenseRequired, e.Code));
        Assert.Equal(110, Assert.Single(f.Attendances.Items).FreeEntries);
        Assert.Equal(1, f.Saves);

        // Al renovarla vuelve a estar todo.
        f.Licensed = true;
        Assert.True((await f.Get(f.ClubUser).Handle(new(null), default)).Matches.Single(m => m.MatchId == f.Played.Id).Recorded);
    }

    [Fact]
    public async Task The_season_lists_only_the_home_matches_with_what_was_recorded_and_the_last_prices()
    {
        var f = new AttendanceFixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, 60, [new(null, "General", 500, 120), new(null, "Socios", 300, 50)], null, null), default);
        // Lo que se apuntó antes de un partido de fuera (antes solo había una taquilla por partido de cualquier lado) no sale.
        f.Attendances.Add(AttendanceFixture.Recorded(f.Club.Id, f.Team.Id, f.Away.Id, 40, f.Clock.Now));

        var season = await f.Get(f.ClubUser).Handle(new(null), default);

        // Del más reciente al más antiguo, solo en casa y sin el cancelado.
        Assert.Equal([f.Upcoming.Id, f.Today.Id, f.Played.Id], season.Matches.Select(m => m.MatchId));
        Assert.Equal([false, false, true], season.Matches.Select(m => m.Recorded));
        Assert.Equal([false, false, true], season.Matches.Select(m => m.Started));
        Assert.Equal([false, true, false], season.Matches.Select(m => m.IsToday));
        Assert.Equal([false, true, false], season.Matches.Select(m => m.CanOpen));
        Assert.Equal([false, true, true], season.Matches.Select(m => m.CanRecord));
        var played = season.Matches.Single(m => m.MatchId == f.Played.Id);
        Assert.Equal((230, 60, 170, 75_000L), (played.Spectators, played.FreeEntries, played.TicketsSold, played.RevenueCents));
        Assert.All(season.Matches.Where(m => !m.Recorded), m => Assert.Equal(((int?)null, 0, 0L), (m.Spectators, m.TicketsSold, m.RevenueCents)));
        // Los tipos y precios de la última taquilla, para proponerlos en la siguiente.
        Assert.Equal([("General", 500), ("Socios", 300)], season.LastTickets.Select(t => (t.Name, t.PriceCents)));
        Assert.Equal([f.Team.Id], season.Teams.Select(t => t.TeamId));
        Assert.Equal("EUR", season.Currency);
    }

    [Fact]
    public async Task A_cancelled_match_is_listed_only_if_it_already_had_its_ticket_office()
    {
        var f = new AttendanceFixture();
        f.Attendances.Add(AttendanceFixture.Recorded(f.Club.Id, f.Team.Id, f.Cancelled.Id, 35, f.Clock.Now));

        var season = await f.Get(f.ClubUser).Handle(new(null), default);

        var cancelled = season.Matches.Single(m => m.MatchId == f.Cancelled.Id);
        Assert.Equal((true, 35, false, false), (cancelled.Recorded, cancelled.Spectators, cancelled.CanOpen, cancelled.CanRecord));
    }

    [Fact]
    public async Task Deleting_the_attendance_leaves_the_match_unrecorded()
    {
        var f = new AttendanceFixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, 110, [new(null, "General", 500, 120)], null, null), default);

        var row = await f.Delete(f.ClubUser).Handle(new(f.Played.Id), default);

        Assert.Equal((false, (int?)null, 0, 0L), (row.Recorded, row.Spectators, row.TicketsSold, row.RevenueCents));
        Assert.Empty(f.Attendances.Items);
        Assert.Equal(2, f.Saves);
        Assert.False((await f.Get(f.ClubUser).Handle(new(null), default)).Matches.Single(m => m.MatchId == f.Played.Id).Recorded);

        // Sin taquilla apuntada no hay nada que borrar ni que guardar.
        await f.Delete(f.ClubUser).Handle(new(f.Played.Id), default);
        Assert.Equal(2, f.Saves);
    }

    [Fact]
    public async Task The_export_is_a_spreadsheet_for_a_spanish_excel_with_only_the_home_matches_a_line_per_ticket_and_a_total()
    {
        var f = new AttendanceFixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, 60, [new(null, "General", 500, 120), new(null, "Socios", 300, 50)], "Lluvia; poca gente", null), default);
        await f.Record(f.ClubUser).Handle(new(f.Today.Id, 10, [new(null, "General", 500, 30)], null, null), default);
        f.Attendances.Add(AttendanceFixture.Recorded(f.Club.Id, f.Team.Id, f.Away.Id, 40, f.Clock.Now));

        var export = await f.Export(f.ClubUser).Handle(new(null), default);

        Assert.Equal(Encoding.UTF8.GetPreamble(), export.Content[..3]);
        Assert.Equal("Taquilla del club temporada.csv", export.FileName);
        var lines = Lines(export);
        Assert.Equal("Fecha;Jornada o tipo;Equipo;Local;Visitante;Resultado;Asistentes;Sin entrada;Tipo de entrada;Precio (€);Vendidas;Importe (€);Notas", lines[0]);
        // Del más antiguo al más reciente, una línea por tipo de entrada y sin el de fuera.
        Assert.Equal(3, lines.Count(l => l.Length > 0 && !l.StartsWith("Fecha") && !l.StartsWith("Total")));
        Assert.EndsWith(";2;CD Vallobín;CD Vallobín;Real Titánico;2-1;230;60;General;5,00;120;600,00;\"Lluvia; poca gente\"", lines[1]);
        Assert.EndsWith(";2;CD Vallobín;CD Vallobín;Real Titánico;2-1;230;60;Socios;3,00;50;150,00;\"Lluvia; poca gente\"", lines[2]);
        Assert.EndsWith(";6;CD Vallobín;CD Vallobín;UD Llanera;;40;10;General;5,00;30;150,00;", lines[3]);
        Assert.Equal("Total;;;;;2 partidos;270;70;;;200;900,00;", lines[^1]);

        var ofTeam = await f.Export(f.ClubUser).Handle(new(f.Team.Id), default);
        Assert.Equal("Total;;;;;2 partidos;270;70;;;200;900,00;", Lines(ofTeam)[^1]);
        Assert.Equal("Taquilla CD Vallobín temporada.csv", ofTeam.FileName);
    }

    [Fact]
    public async Task The_export_can_take_one_match_or_a_few_and_names_the_file_after_them()
    {
        var f = new AttendanceFixture();
        await f.Record(f.ClubUser).Handle(new(f.Played.Id, 60, [new(null, "General", 500, 120)], null, null), default);
        await f.Record(f.ClubUser).Handle(new(f.Today.Id, 10, [new(null, "General", 500, 30)], null, null), default);

        var one = await f.Export(f.ClubUser).Handle(new(null, [f.Played.Id]), default);
        Assert.Equal("Taquilla CD Vallobín - Real Titánico 27-11-2026.csv", one.FileName);
        Assert.Equal("Total;;;;;1 partido;180;60;;;120;600,00;", Lines(one)[^1]);

        // Los que no tienen taquilla apuntada (o no son del club) no salen.
        var few = await f.Export(f.ClubUser).Handle(new(null, [f.Played.Id, f.Today.Id, f.Upcoming.Id, f.Foreign.Id]), default);
        Assert.Equal("Taquilla del club temporada (2 partidos).csv", few.FileName);
        Assert.Equal("Total;;;;;2 partidos;220;70;;;150;750,00;", Lines(few)[^1]);

        var all = await f.Export(f.ClubUser).Handle(new(null, []), default);
        Assert.Equal("Taquilla del club temporada.csv", all.FileName);
    }

    private static List<string> Lines(AttendanceExportDto export) =>
        Encoding.UTF8.GetString(export.Content, 3, export.Content.Length - 3)
            .Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where((l, i) => l.Length > 0 || i == 0)
            .ToList();
}

internal sealed record AttendanceUser(
    Guid? UserId, Guid? ClubId = null, Guid? CoachId = null, Guid? PlayerId = null, AccountType? Type = null, bool Admin = false) : ICurrentUser
{
    public bool IsAuthenticated => UserId is not null;
    public AccountType? AccountType => Type;
    public bool IsAdmin => Admin;
}

// Un club con un equipo y su temporada a domingo 29-11-2026 a mediodía (hora de España): un partido de fuera, uno en casa
// jugado, el de hoy por la tarde, uno de la semana que viene, uno cancelado y uno de otros dos equipos.
internal sealed class AttendanceFixture
{
    public static readonly DateTimeOffset Start = new(2026, 11, 29, 11, 0, 0, TimeSpan.Zero);

    public Club Club { get; } = Club.Register(Guid.NewGuid(), "CD Vallobín", Start);
    public Club RivalClub { get; } = Club.Register(Guid.NewGuid(), "Real Titánico", Start);
    public Team Team { get; } = Team.Create("CD Vallobín", "VAL", null);
    public Team Rival { get; } = Team.Create("Real Titánico", "TIT", null);
    public Team Third { get; } = Team.Create("UD Llanera", "LLA", null);
    public Competition Competition { get; } = Competition.Create("Liga", "Primera", CompetitionLevel.Regional, 1, null, "Asturias", null);
    public Guid SeasonId { get; }
    public Match Away { get; }
    public Match Played { get; }
    public Match Today { get; }
    public Match Upcoming { get; }
    public Match Cancelled { get; }
    public Match Foreign { get; }
    public MemoryAttendances Attendances { get; } = new();
    public List<OwnMatch> OwnMatches { get; } = [];
    public ManualClock Clock { get; } = new() { Now = Start };
    public AttendanceUser ClubUser => new(Club.UserId, ClubId: Club.Id, Type: AccountType.Club);
    public static AttendanceUser Anonymous => new(null);
    public int Saves { get; private set; }
    public bool Licensed { get; set; } = true;
    private readonly List<Match> _matches = [];

    public AttendanceFixture()
    {
        var season = Competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
        Competition.MarkCurrent(season.Id);
        SeasonId = season.Id;
        Club.AddTeam(Team.Id, Start);
        RivalClub.AddTeam(Rival.Id, Start);

        Away = Match.Schedule(season.Id, 1, Rival.Id, Team.Id, Start.AddDays(-9), null, null);
        Away.RecordResult(1, 0, Start.AddDays(-9).AddHours(2));
        Played = Match.Schedule(season.Id, 2, Team.Id, Rival.Id, Start.AddDays(-2), null, null);
        Played.RecordResult(2, 1, Start.AddDays(-2).AddHours(2));
        Today = Match.Schedule(season.Id, 6, Team.Id, Third.Id, Start.AddHours(4), null, null);
        Upcoming = Match.Schedule(season.Id, 7, Team.Id, Rival.Id, Start.AddDays(5), null, null);
        Cancelled = Match.Schedule(season.Id, 5, Team.Id, Third.Id, Start.AddDays(-5), null, null);
        Cancelled.Cancel();
        Foreign = Match.Schedule(season.Id, 2, Rival.Id, Third.Id, Start.AddDays(-2), null, null);
        Foreign.RecordResult(0, 0, Start.AddDays(-2).AddHours(2));
        _matches.AddRange([Away, Played, Today, Upcoming, Cancelled, Foreign]);
    }

    public Match Add(Match match)
    {
        _matches.Add(match);
        return match;
    }

    // Una taquilla apuntada a mano sin pasar por los handlers (lo que quedó de antes o de otra temporada).
    public static MatchAttendance Recorded(Guid clubId, Guid teamId, Guid matchId, int freeEntries, DateTimeOffset now)
    {
        var attendance = MatchAttendance.Create(clubId, teamId, matchId, now);
        attendance.Record(freeEntries, [], null, now);
        return attendance;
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
    private IOwnMatchStore OwnStore => TestStub.Of<IOwnMatchStore>((method, args) => method switch
    {
        nameof(IOwnMatchStore.GetByIdAsync) => Task.FromResult(OwnMatches.FirstOrDefault(m => m.Id == (Guid)args![0]!)),
        nameof(IOwnMatchStore.GetByClubAsync) => Task.FromResult<IReadOnlyList<OwnMatch>>(OwnMatches.Where(m => m.ClubId == (Guid)args![0]!).ToList()),
        nameof(IOwnMatchStore.Add) => Done(() => OwnMatches.Add((OwnMatch)args![0]!)),
        nameof(IOwnMatchStore.Remove) => Done(() => OwnMatches.Remove((OwnMatch)args![0]!)),
        _ => throw new NotSupportedException(method),
    });
    private static object? Done(Action action)
    {
        action();
        return null;
    }
    private HomeFixtures Fixtures => new(Matches, OwnStore);
    private IUnitOfWork Unit => TestStub.Of<IUnitOfWork>((_, _) => Task.FromResult(++Saves));
    // Con licencia, la prueba recién empezada; sin ella, una prueba que acabó hace un mes.
    private ILicenseGate Licenses => TestStub.Of<ILicenseGate>((method, args) => method == nameof(ILicenseGate.EnsureForClubAsync)
        ? Task.FromResult(AccountLicense.StartForClub(((Club)args![0]!).Id, DateOnly.FromDateTime(Start.UtcDateTime).AddDays(Licensed ? 0 : -60), 30, Start))
        : throw new NotSupportedException(method));

    public RecordMatchAttendanceHandler Record(ICurrentUser user) => new(user, Clubs, Licenses, Teams, Fixtures, Attendances, Unit, Clock);

    public DeleteMatchAttendanceHandler Delete(ICurrentUser user) => new(user, Clubs, Licenses, Teams, Fixtures, Attendances, Unit, Clock);

    public GetClubAttendanceHandler Get(ICurrentUser user, ISeasonContext? seasons = null) =>
        new(user, Clubs, Licenses, Teams, Matches, OwnStore, Competitions, seasons ?? new NoSeasons(), Attendances, Clock);

    public CreateOwnMatchHandler CreateOwn(ICurrentUser user) => new(user, Clubs, Licenses, Teams, OwnStore, Attendances, Unit, Clock);

    public UpdateOwnMatchHandler UpdateOwn(ICurrentUser user) => new(user, Clubs, Licenses, Teams, OwnStore, Attendances, Unit, Clock);

    public DeleteOwnMatchHandler DeleteOwn(ICurrentUser user) => new(user, Clubs, Licenses, OwnStore, Attendances, Unit, Clock);

    public ExportClubAttendanceHandler Export(ICurrentUser user) => new(Get(user));

    private BoxOfficeAccess Access(ICurrentUser user) => new(user, Clubs, Licenses, Fixtures, Attendances, Clock);

    private BoxOfficeView View => new(Attendances, Teams, Clock);

    public GetBoxOfficeHandler BoxOffice(ICurrentUser user) => new(Access(user), View);

    public GetBoxOfficeStampHandler Stamp(ICurrentUser user) => new(Access(user), Attendances);

    public SetBoxOfficeTicketsHandler SetTickets(ICurrentUser user) => new(Access(user), View, Attendances, Unit, Clock);

    public OpenBoxOfficeHandler Open(ICurrentUser user) => new(Access(user), View, Attendances, Unit, Clock);

    public RecordBoxOfficeEntriesHandler Entries(ICurrentUser user) => new(Access(user), View, Attendances, Unit, Clock);

    public CloseBoxOfficeHandler Close(ICurrentUser user) => new(Access(user), View, Unit, Clock);

    public CreateDoorLinkHandler CreateLink(ICurrentUser user) => new(Access(user), View, Attendances, Unit, Clock);

    public RemoveDoorLinkHandler RemoveLink(ICurrentUser user) => new(Access(user), View, Unit, Clock);
}

internal sealed class MemoryAttendances : IMatchAttendanceStore
{
    public List<MatchAttendance> Items { get; } = [];
    public List<MatchAttendanceEntry> Entries { get; } = [];

    public Task<MatchAttendance?> GetAsync(Guid clubId, Guid matchId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.FirstOrDefault(a => a.ClubId == clubId && a.EventId == matchId));

    public Task<MatchAttendance?> GetByDoorTokenAsync(string token, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.FirstOrDefault(a => a.DoorToken == token));

    public Task<IReadOnlyList<MatchAttendance>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<MatchAttendance>>(Items.Where(a => a.ClubId == clubId).ToList());

    public Task<IReadOnlyDictionary<Guid, AttendanceEntryTotals>> EntryTotalsAsync(
        IReadOnlyCollection<Guid> attendanceIds, Guid? deviceId, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Guid, AttendanceEntryTotals>();
        foreach (var id in attendanceIds)
        {
            var all = Entries.Where(e => e.AttendanceId == id).ToList();
            if (all.Count == 0) continue;
            var live = all.Where(e => e.UndoneAt is null).ToList();
            var mine = live.Where(e => e.DeviceId == deviceId).ToList();
            result[id] = new AttendanceEntryTotals(
                ByTicket(live), live.Count(e => e.TicketId is null), ByTicket(mine), mine.Count(e => e.TicketId is null), AttendanceEntryStamp.Of(all));
        }
        return Task.FromResult<IReadOnlyDictionary<Guid, AttendanceEntryTotals>>(result);
    }

    private static Dictionary<Guid, int> ByTicket(IEnumerable<MatchAttendanceEntry> entries) =>
        entries.Where(e => e.TicketId is not null).GroupBy(e => e.TicketId!.Value).ToDictionary(g => g.Key, g => g.Count());

    public Task<AttendanceEntryStamp> EntryStampAsync(Guid attendanceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(AttendanceEntryStamp.Of(Entries.Where(e => e.AttendanceId == attendanceId).ToList()));

    public Task<int> OtherDevicesSinceAsync(Guid attendanceId, Guid? deviceId, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        Task.FromResult(Entries.Where(e => e.AttendanceId == attendanceId && e.RecordedAt >= since && e.DeviceId != deviceId).Select(e => e.DeviceId).Distinct().Count());

    public Task<IReadOnlyList<MatchAttendanceEntry>> GetEntriesAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<MatchAttendanceEntry>>(Entries.Where(e => entryIds.Contains(e.Id)).ToList());

    public Task<IReadOnlyList<MatchAttendanceEntry>> GetAllEntriesAsync(Guid attendanceId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<MatchAttendanceEntry>>(Entries.Where(e => e.AttendanceId == attendanceId).ToList());

    public void Add(MatchAttendance attendance) => Items.Add(attendance);

    public void Remove(MatchAttendance attendance)
    {
        Items.Remove(attendance);
        Entries.RemoveAll(e => e.AttendanceId == attendance.Id);
    }

    public void AddEntry(MatchAttendanceEntry entry) => Entries.Add(entry);

    public void RemoveEntries(IEnumerable<MatchAttendanceEntry> entries)
    {
        foreach (var entry in entries.ToList()) Entries.Remove(entry);
    }
}
