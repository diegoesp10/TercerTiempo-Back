using System.Text;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Attendance;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Seasons;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;

namespace TercerTiempo.Application.Tests;

// Partidos propios del club en la taquilla: los que no trae la liga (amistosos, copa, torneos...). Se crean desde la
// taquilla y su taquilla funciona como la de cualquier partido en casa.
public class OwnMatchTests
{
    private static readonly Guid Device = Guid.NewGuid();

    [Fact]
    public async Task A_friendly_added_from_the_box_office_lists_as_a_home_match_and_its_box_office_runs_like_any_other()
    {
        var f = new AttendanceFixture();

        var row = await f.CreateOwn(f.ClubUser).Handle(Friendly(f, AttendanceFixture.Start.AddHours(8)), default);

        var own = Assert.Single(f.OwnMatches);
        Assert.Equal((own.Id, f.Team.Id, true, true, false), (row.MatchId, row.TeamId, row.IsToday, row.CanOpen, row.Recorded));
        Assert.Equal((OwnMatchKind.Friendly, "Real Titánico ‘B’", (string?)null), (row.Own!.Kind, row.Own.Opponent, row.Own.Title));
        Assert.Equal(("CD Vallobín", "Real Titánico ‘B’", "RTB", 0), (row.Match.HomeTeam.Name, row.Match.AwayTeam.Name, row.Match.AwayTeam.ShortName, row.Match.Matchday));
        var listed = (await f.Get(f.ClubUser).Handle(new(null), default)).Matches;
        Assert.Contains(listed, m => m.MatchId == own.Id && m.Own is not null);
        Assert.Contains(listed, m => m.MatchId == f.Today.Id && m.Own is null);

        var box = await f.Open(f.ClubUser).Handle(new(new BoxOfficeKey.OfClub(own.Id), [new(null, "General", 300)], Device), default);
        Assert.Equal((BoxOfficeStatus.Open, OwnMatchKind.Friendly), (box.Status, box.Own!.Kind));
        var saved = Assert.Single(f.Attendances.Items);
        Assert.Equal(((Guid?)null, (Guid?)own.Id, f.Team.Id), (saved.MatchId, saved.OwnMatchId, saved.TeamId));

        var link = await f.CreateLink(f.ClubUser).Handle(new(own.Id), default);
        var door = await f.BoxOffice(AttendanceFixture.Anonymous).Handle(new(new BoxOfficeKey.OfDoor(link.DoorToken!), Device), default);
        Assert.Equal((true, BoxOfficeStatus.Open, "Real Titánico ‘B’"), (door.ByDoor, door.Status, door.Match.AwayTeam.Name));
    }

    [Fact]
    public async Task It_needs_a_rival_or_a_name_a_team_of_the_club_and_a_date_within_a_year()
    {
        var f = new AttendanceFixture();
        var at = AttendanceFixture.Start.AddDays(3);

        var nameless = await Assert.ThrowsAsync<DomainException>(() =>
            f.CreateOwn(f.ClubUser).Handle(new(f.Team.Id, OwnMatchKind.Cup, "  ", null, at, null), default));
        var notOurs = await Assert.ThrowsAsync<ForbiddenException>(() =>
            f.CreateOwn(f.ClubUser).Handle(new(f.Rival.Id, OwnMatchKind.Friendly, "UD Llanera", null, at, null), default));
        var tooFar = await Assert.ThrowsAsync<DomainException>(() =>
            f.CreateOwn(f.ClubUser).Handle(Friendly(f, AttendanceFixture.Start.AddDays(401)), default));

        Assert.Equal((ErrorCode.OwnMatchNameRequired, ErrorCode.ClubTeamNotLinked, ErrorCode.OwnMatchDateOutOfRange), (nameless.Code, notOurs.Code, tooFar.Code));
        Assert.Empty(f.OwnMatches);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task A_tournament_without_a_rival_goes_by_its_name_and_is_recorded_by_hand_from_its_day()
    {
        var f = new AttendanceFixture();
        var row = await f.CreateOwn(f.ClubUser).Handle(
            new(f.Team.Id, OwnMatchKind.Tournament, null, " Torneo de Navidad ", AttendanceFixture.Start.AddDays(-1), "Polideportivo"), default);

        Assert.Equal(("Torneo de Navidad", "Polideportivo", true), (row.Match.AwayTeam.Name, row.Match.Venue, row.CanRecord));
        var recorded = await f.Record(f.ClubUser).Handle(new(row.MatchId, 40, [new(null, "General", 200, 100)], null, null), default);
        Assert.Equal((true, 140, 20_000L), (recorded.Recorded, recorded.Spectators, recorded.RevenueCents));

        var csv = Encoding.UTF8.GetString((await f.Export(f.ClubUser).Handle(new(null), default)).Content);
        Assert.Contains("Torneo · Torneo de Navidad;CD Vallobín;CD Vallobín;;", csv);
        // Exportado solo, el archivo va por su nombre, sin «Local - Visitante».
        var alone = await f.Export(f.ClubUser).Handle(new(null, [row.MatchId]), default);
        Assert.Equal("Taquilla Torneo de Navidad 28-11-2026.csv", alone.FileName);
    }

    [Fact]
    public async Task Changing_it_carries_its_box_office_and_nothing_changes_or_goes_while_it_is_open()
    {
        var f = new AttendanceFixture();
        f.Club.AddTeam(f.Third.Id, AttendanceFixture.Start);
        var row = await f.CreateOwn(f.ClubUser).Handle(Friendly(f, AttendanceFixture.Start.AddHours(8)), default);
        await f.Open(f.ClubUser).Handle(new(new BoxOfficeKey.OfClub(row.MatchId), [new(null, "General", 300)], Device), default);

        var change = new UpdateOwnMatchCommand(row.MatchId, f.Third.Id, OwnMatchKind.Cup, "Real Titánico ‘B’", "Copa Federación", AttendanceFixture.Start.AddHours(8), null);
        var whileOpen = await Assert.ThrowsAsync<ConflictException>(() => f.UpdateOwn(f.ClubUser).Handle(change, default));
        var deleteWhileOpen = await Assert.ThrowsAsync<ConflictException>(() => f.DeleteOwn(f.ClubUser).Handle(new(row.MatchId), default));
        Assert.Equal((ErrorCode.OwnMatchBoxOfficeOpen, ErrorCode.OwnMatchBoxOfficeOpen), (whileOpen.Code, deleteWhileOpen.Code));

        await f.Close(f.ClubUser).Handle(new(new BoxOfficeKey.OfClub(row.MatchId), Device), default);
        var changed = await f.UpdateOwn(f.ClubUser).Handle(change, default);

        Assert.Equal((f.Third.Id, OwnMatchKind.Cup, "Copa Federación", true), (changed.TeamId, changed.Own!.Kind, changed.Own.Title, changed.Recorded));
        Assert.Equal(f.Third.Id, Assert.Single(f.Attendances.Items).TeamId);

        Assert.True(await f.DeleteOwn(f.ClubUser).Handle(new(row.MatchId), default));
        Assert.Empty(f.OwnMatches);
        Assert.Empty(f.Attendances.Items);
    }

    [Fact]
    public async Task Another_club_neither_sees_nor_changes_nor_deletes_it()
    {
        var f = new AttendanceFixture();
        var row = await f.CreateOwn(f.ClubUser).Handle(Friendly(f, AttendanceFixture.Start.AddHours(8)), default);
        var rival = new AttendanceUser(f.RivalClub.UserId, ClubId: f.RivalClub.Id, Type: AccountType.Club);

        await Assert.ThrowsAsync<NotFoundException>(() => f.BoxOffice(rival).Handle(new(new BoxOfficeKey.OfClub(row.MatchId), Device), default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.DeleteOwn(rival).Handle(new(row.MatchId), default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.UpdateOwn(rival).Handle(
            new(row.MatchId, f.Rival.Id, OwnMatchKind.Friendly, "Otro", null, AttendanceFixture.Start, null), default));
        Assert.DoesNotContain((await f.Get(rival).Handle(new(null), default)).Matches, m => m.MatchId == row.MatchId);
        Assert.Single(f.OwnMatches);
    }

    [Fact]
    public async Task The_current_season_also_lists_the_later_ones_and_a_past_season_only_its_dates()
    {
        var f = new AttendanceFixture();
        var current = SeasonYear.Create("2026/2027", new(2026, 8, 1), new(2027, 6, 30));
        var past = SeasonYear.Create("2025/2026", new(2025, 8, 1), new(2026, 6, 30));
        var inSeason = (await f.CreateOwn(f.ClubUser).Handle(Friendly(f, AttendanceFixture.Start.AddDays(2)), default)).MatchId;
        var preseason = (await f.CreateOwn(f.ClubUser).Handle(Friendly(f, new DateTimeOffset(2027, 7, 20, 18, 0, 0, TimeSpan.Zero)), default)).MatchId;
        var before = (await f.CreateOwn(f.ClubUser).Handle(Friendly(f, new DateTimeOffset(2026, 6, 20, 18, 0, 0, TimeSpan.Zero)), default)).MatchId;

        async Task<Guid[]> Own(SeasonYear selected) =>
            (await f.Get(f.ClubUser, new Seasons(selected, current)).Handle(new(null), default)).Matches
                .Where(m => m.Own is not null).Select(m => m.MatchId).Order().ToArray();

        Assert.Equal(new[] { inSeason, preseason }.Order(), await Own(current));
        Assert.Equal([before], await Own(past));
    }

    private static CreateOwnMatchCommand Friendly(AttendanceFixture f, DateTimeOffset at) =>
        new(f.Team.Id, OwnMatchKind.Friendly, "Real Titánico ‘B’", null, at, null);

    private sealed class Seasons(SeasonYear selected, SeasonYear current) : ISeasonContext
    {
        public Task<SeasonYear?> SelectedAsync(CancellationToken cancellationToken = default) => Task.FromResult<SeasonYear?>(selected);
        public Task<SeasonYear?> CurrentAsync(CancellationToken cancellationToken = default) => Task.FromResult<SeasonYear?>(current);
        public Task EnsureEditableAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
