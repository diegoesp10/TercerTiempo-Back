using TercerTiempo.Application.Attendance;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;

namespace TercerTiempo.Application.Tests;

// La taquilla en directo: el día del partido se abre, en la puerta se toca un botón por cada persona que entra (desde uno o
// varios móviles, con la cuenta del club o con el enlace de la puerta) y al cerrarla el partido queda apuntado.
public class BoxOfficeTests
{
    private static readonly Guid Device = Guid.NewGuid();

    [Fact]
    public async Task The_club_opens_it_on_match_day_with_its_ticket_types_and_the_match_counts_as_recorded()
    {
        var f = new AttendanceFixture();

        var box = await Open(f);

        Assert.Equal((BoxOfficeStatus.Open, false, false, 0, 0L), (box.Status, box.CanOpen, box.ByDoor, box.People, box.RevenueCents));
        Assert.Equal([("General", 500, 0), ("Socios", 300, 0)], box.Tickets.Select(t => (t.Name, t.PriceCents, t.Count)));
        Assert.Equal(("CD Vallobín", "EUR"), (box.TeamName, box.Currency));
        var row = (await f.Get(f.ClubUser).Handle(new(null), default)).Matches.Single(m => m.MatchId == f.Today.Id);
        Assert.Equal((true, true, false, false, 0), (row.IsOpen, row.Recorded, row.CanOpen, row.CanRecord, row.Spectators));
        Assert.Equal(1, f.Saves);

        // Abrirla otra vez no cambia nada.
        await f.Open(f.ClubUser).Handle(new(Club(f), null, Device), default);
        Assert.Equal(1, f.Saves);
    }

    [Fact]
    public async Task It_only_opens_on_match_day_and_never_away_or_for_a_postponed_or_cancelled_match()
    {
        var f = new AttendanceFixture();
        var postponed = f.Add(Match.Schedule(f.SeasonId, 8, f.Team.Id, f.Rival.Id, AttendanceFixture.Start.AddHours(2), null, null));
        postponed.Postpone();

        foreach (var match in new[] { f.Upcoming, f.Played, f.Cancelled, postponed })
        {
            var error = await Assert.ThrowsAsync<ConflictException>(() => f.Open(f.ClubUser).Handle(new(new BoxOfficeKey.OfClub(match.Id), null, Device), default));
            Assert.Equal(ErrorCode.AttendanceNotMatchDay, error.Code);
        }
        var away = await Assert.ThrowsAsync<ConflictException>(() => f.Open(f.ClubUser).Handle(new(new BoxOfficeKey.OfClub(f.Away.Id), null, Device), default));
        Assert.Equal(ErrorCode.AttendanceAwayMatch, away.Code);
        Assert.Empty(f.Attendances.Items);
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task Each_tap_counts_once_even_when_it_is_sent_again()
    {
        var f = new AttendanceFixture();
        var general = (await Open(f)).Tickets[0].Id;
        var first = Enter(general, f.Clock.Now);

        var result = await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [first, Enter(general, f.Clock.Now), Enter(null, f.Clock.Now)]), default);

        Assert.Empty(result.Rejected);
        Assert.Equal((3, 1_000L, 2, 1), (result.BoxOffice.People, result.BoxOffice.RevenueCents, result.BoxOffice.Tickets[0].Count, result.BoxOffice.FreeEntries));

        // Un móvil que no recibió la respuesta lo vuelve a mandar: no cuenta dos veces ni guarda nada.
        var again = await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [first]), default);
        Assert.Equal(3, again.BoxOffice.People);
        Assert.Equal(3, f.Attendances.Entries.Count);
        Assert.Equal(2, f.Saves);
    }

    [Fact]
    public async Task Undo_takes_a_tap_back_and_undoing_it_again_changes_nothing()
    {
        var f = new AttendanceFixture();
        var general = (await Open(f)).Tickets[0].Id;
        var tap = Enter(general, f.Clock.Now);
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [tap, Enter(null, f.Clock.Now)]), default);

        var undone = await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Undo(tap.Id, f.Clock.Now)]), default);

        Assert.Equal((1, 0, 0L), (undone.BoxOffice.People, undone.BoxOffice.Tickets[0].Count, undone.BoxOffice.RevenueCents));
        var saves = f.Saves;
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Undo(tap.Id, f.Clock.Now)]), default);
        // Deshacer uno que nunca llegó (se quedó sin cobertura y se deshizo antes de mandarlo) tampoco hace nada.
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Undo(Guid.NewGuid(), f.Clock.Now)]), default);
        Assert.Equal(saves, f.Saves);
        Assert.Equal(1, (await f.BoxOffice(f.ClubUser).Handle(new(Club(f), Device), default)).People);
    }

    [Fact]
    public async Task A_tap_and_its_undo_sent_together_from_a_queue_cancel_out()
    {
        var f = new AttendanceFixture();
        var general = (await Open(f)).Tickets[0].Id;
        var tap = Enter(general, f.Clock.Now);

        var result = await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [tap, Enter(null, f.Clock.Now), Undo(tap.Id, f.Clock.Now)]), default);

        Assert.Empty(result.Rejected);
        Assert.Equal((1, 0L), (result.BoxOffice.People, result.BoxOffice.RevenueCents));
    }

    [Fact]
    public async Task Two_doors_count_together_and_each_one_sees_what_it_counted()
    {
        var f = new AttendanceFixture();
        var box = await Open(f);
        var (general, socios) = (box.Tickets[0].Id, box.Tickets[1].Id);
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());

        await f.Entries(f.ClubUser).Handle(new(Club(f), a, [Enter(general, f.Clock.Now), Enter(general, f.Clock.Now)]), default);
        var fromB = (await f.Entries(f.ClubUser).Handle(new(Club(f), b, [Enter(socios, f.Clock.Now), Enter(null, f.Clock.Now)]), default)).BoxOffice;

        Assert.Equal((4, 1_300L), (fromB.People, fromB.RevenueCents));
        Assert.Equal((2, 300L, 1, 1), (fromB.PeopleMine, fromB.RevenueMineCents, fromB.FreeEntriesMine, fromB.OtherDevices));
        var seenByA = await f.BoxOffice(f.ClubUser).Handle(new(Club(f), a), default);
        Assert.Equal((4, 2, 1_000L, 1), (seenByA.People, seenByA.PeopleMine, seenByA.RevenueMineCents, seenByA.OtherDevices));
        Assert.Equal([2, 0], seenByA.Tickets.Select(t => t.Mine));
    }

    [Fact]
    public async Task Closing_leaves_the_match_recorded_and_a_tap_made_before_closing_still_counts()
    {
        var f = new AttendanceFixture();
        var general = (await Open(f)).Tickets[0].Id;
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Enter(general, f.Clock.Now)]), default);
        f.Clock.Now = f.Clock.Now.AddHours(2);
        var closedAt = f.Clock.Now;

        var closed = await f.Close(f.ClubUser).Handle(new(Club(f), Device), default);

        // La cuenta del club la puede volver a abrir el mismo día.
        Assert.Equal((BoxOfficeStatus.Closed, true, closedAt), (closed.Status, closed.CanOpen, closed.ClosedAt));
        var saves = f.Saves;
        await f.Close(f.ClubUser).Handle(new(Club(f), Device), default);
        Assert.Equal(saves, f.Saves);

        // Un móvil que estaba sin cobertura manda su cola al rato: cuenta lo que se tocó antes de cerrar, no lo de después.
        f.Clock.Now = closedAt.AddMinutes(10);
        var late = await f.Entries(f.ClubUser).Handle(new(Club(f), Guid.NewGuid(),
            [Enter(general, closedAt.AddMinutes(-1)), Enter(general, closedAt.AddMinutes(5))]), default);
        Assert.Equal([ErrorCode.AttendanceBoxOfficeClosed], late.Rejected.Select(r => r.Code));
        Assert.Equal(2, late.BoxOffice.Tickets[0].Count);

        var row = (await f.Get(f.ClubUser).Handle(new(null), default)).Matches.Single(m => m.MatchId == f.Today.Id);
        Assert.Equal((true, false, 2, 1_000L, true, true), (row.Recorded, row.IsOpen, row.Spectators, row.RevenueCents, row.CanRecord, row.CanOpen));
    }

    [Fact]
    public async Task A_correction_by_hand_takes_in_the_door_taps_and_needs_the_box_office_closed()
    {
        var f = new AttendanceFixture();
        var box = await Open(f);
        var (general, socios) = (box.Tickets[0].Id, box.Tickets[1].Id);
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device,
            [Enter(general, f.Clock.Now), Enter(general, f.Clock.Now), Enter(general, f.Clock.Now), Enter(null, f.Clock.Now), Enter(null, f.Clock.Now)]), default);
        var stamp = Row(await f.Get(f.ClubUser).Handle(new(null), default), f).Stamp;

        var whileOpen = await Assert.ThrowsAsync<ConflictException>(() => f.Record(f.ClubUser).Handle(new(f.Today.Id, 2, [new(general, "General", 500, 5)], null, stamp), default));
        var deleteWhileOpen = await Assert.ThrowsAsync<ConflictException>(() => f.Delete(f.ClubUser).Handle(new(f.Today.Id), default));
        Assert.All(new[] { whileOpen, deleteWhileOpen }, e => Assert.Equal(ErrorCode.AttendanceBoxOfficeOpen, e.Code));

        f.Clock.Now = f.Clock.Now.AddHours(2);
        var closedAt = f.Clock.Now;
        await f.Close(f.ClubUser).Handle(new(Club(f), Device), default);
        var row = Row(await f.Get(f.ClubUser).Handle(new(null), default), f);
        Assert.Equal((5, 2, 3), (row.Spectators, row.FreeEntries, row.TicketsSold));

        // Al contar las entradas en papel salen dos generales y una de socio más: se corrige con las cifras buenas.
        f.Clock.Now = f.Clock.Now.AddMinutes(30);
        var corrected = await f.Record(f.ClubUser).Handle(new(f.Today.Id, 2,
            [new(general, "General", 500, 5), new(socios, "Socios", 300, 1)], "Contadas a la salida", row.Stamp), default);

        Assert.Equal((8, 2, 6, 2_800L), (corrected.Spectators, corrected.FreeEntries, corrected.TicketsSold, corrected.RevenueCents));
        Assert.Equal([general, socios], corrected.Tickets.Select(t => t.Id));
        Assert.Empty(f.Attendances.Entries);

        // Corregida, una cola que llega tarde ya no la cambia: lo escrito a mano manda.
        var late = await f.Entries(f.ClubUser).Handle(new(Club(f), Guid.NewGuid(), [Enter(general, closedAt.AddMinutes(-1))]), default);
        Assert.Equal([ErrorCode.AttendanceBoxOfficeClosed], late.Rejected.Select(r => r.Code));
        Assert.Equal(8, late.BoxOffice.People);
    }

    [Fact]
    public async Task A_correction_is_refused_if_more_people_were_counted_meanwhile()
    {
        var f = new AttendanceFixture();
        var general = (await Open(f)).Tickets[0].Id;
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Enter(general, f.Clock.Now)]), default);
        f.Clock.Now = f.Clock.Now.AddHours(2);
        var closedAt = f.Clock.Now;
        await f.Close(f.ClubUser).Handle(new(Club(f), Device), default);
        var stamp = Row(await f.Get(f.ClubUser).Handle(new(null), default), f).Stamp;

        f.Clock.Now = closedAt.AddMinutes(1);
        await f.Entries(f.ClubUser).Handle(new(Club(f), Guid.NewGuid(), [Enter(general, closedAt.AddSeconds(-30))]), default);
        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            f.Record(f.ClubUser).Handle(new(f.Today.Id, 0, [new(general, "General", 500, 1)], null, stamp), default));

        Assert.Equal(ErrorCode.AttendanceChanged, error.Code);
        Assert.Equal(2, Row(await f.Get(f.ClubUser).Handle(new(null), default), f).Spectators);
    }

    [Fact]
    public async Task The_stamp_changes_with_each_tap_and_undo_but_not_with_a_repeated_one()
    {
        var f = new AttendanceFixture();
        var general = (await Open(f)).Tickets[0].Id;
        var tap = Enter(general, f.Clock.Now);

        var before = await StampOf(f);
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [tap]), default);
        var after = await StampOf(f);
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [tap]), default);
        var repeated = await StampOf(f);
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Undo(tap.Id, f.Clock.Now)]), default);
        var undone = await StampOf(f);

        Assert.NotEqual(before, after);
        Assert.Equal(after, repeated);
        Assert.NotEqual(after, undone);
        Assert.Equal(undone, (await f.BoxOffice(f.ClubUser).Handle(new(Club(f), Device), default)).Stamp);
    }

    [Fact]
    public async Task A_ticket_type_with_people_counted_cannot_be_removed_but_can_be_renamed_or_repriced()
    {
        var f = new AttendanceFixture();
        var box = await Open(f);
        var (general, socios) = (box.Tickets[0].Id, box.Tickets[1].Id);
        await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Enter(socios, f.Clock.Now)]), default);

        var inUse = await Assert.ThrowsAsync<DomainException>(() => f.SetTickets(f.ClubUser).Handle(new(f.Today.Id, [new(general, "General", 500)]), default));
        Assert.Equal(ErrorCode.AttendanceTicketInUse, inUse.Code);

        var changed = await f.SetTickets(f.ClubUser).Handle(new(f.Today.Id, [new(socios, "Socios y socias", 400), new(null, "Niños", 200)]), default);
        Assert.Equal([("Socios y socias", 400, 1, 400L), ("Niños", 200, 0, 0L)], changed.Tickets.Select(t => (t.Name, t.PriceCents, t.Count, t.AmountCents)));

        // Un móvil que aún tenía el tipo quitado: ese toque no se guarda.
        var stale = await f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Enter(general, f.Clock.Now)]), default);
        Assert.Equal([ErrorCode.AttendanceUnknownTicket], stale.Rejected.Select(r => r.Code));

        // Cerrada, ya no se cambian los tipos: se corrige a mano.
        await f.Close(f.ClubUser).Handle(new(Club(f), Device), default);
        var closed = await Assert.ThrowsAsync<ConflictException>(() => f.SetTickets(f.ClubUser).Handle(new(f.Today.Id, [new(null, "General", 500)]), default));
        Assert.Equal(ErrorCode.AttendanceBoxOfficeClosed, closed.Code);
    }

    [Fact]
    public async Task A_tap_of_another_box_office_is_not_touched()
    {
        var f = new AttendanceFixture();
        var general = (await Open(f)).Tickets[0].Id;
        var other = AttendanceFixture.Recorded(f.Club.Id, f.Team.Id, f.Played.Id, 0, f.Clock.Now);
        other.Open(f.Clock.Now);
        var foreignTap = other.Enter(Guid.NewGuid(), null, Guid.NewGuid(), f.Clock.Now, f.Clock.Now);
        f.Attendances.Add(other);
        f.Attendances.AddEntry(foreignTap);

        var result = await f.Entries(f.ClubUser).Handle(new(Club(f), Device,
            [new(foreignTap.Id, BoxOfficeOperationKind.Enter, general, f.Clock.Now), new(foreignTap.Id, BoxOfficeOperationKind.Undo, null, f.Clock.Now)]), default);

        Assert.Equal([ErrorCode.AttendanceUnknownEntry, ErrorCode.AttendanceUnknownEntry], result.Rejected.Select(r => r.Code));
        Assert.Equal(0, result.BoxOffice.People);
        Assert.Null(foreignTap.UndoneAt);
    }

    [Fact]
    public async Task Taps_need_the_box_office_opened()
    {
        var f = new AttendanceFixture();

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            f.Entries(f.ClubUser).Handle(new(Club(f), Device, [Enter(null, f.Clock.Now)]), default));
        var close = await Assert.ThrowsAsync<ConflictException>(() => f.Close(f.ClubUser).Handle(new(Club(f), Device), default));

        Assert.All(new[] { error, close }, e => Assert.Equal(ErrorCode.AttendanceNotOpened, e.Code));
        Assert.Equal(0, f.Saves);
    }

    [Fact]
    public async Task The_door_link_runs_only_that_box_office_without_an_account()
    {
        var f = new AttendanceFixture();
        await f.SetTickets(f.ClubUser).Handle(new(f.Today.Id, [new(null, "General", 500)]), default);

        var link = await f.CreateLink(f.ClubUser).Handle(new(f.Today.Id), default);

        Assert.Equal(MatchAttendance.DoorTokenLength, link.DoorToken!.Length);
        Assert.Equal(new DateOnly(2026, 11, 30), link.DoorLinkLastDay);
        // Antes de abrirla, preparada no cuenta como apuntada.
        Assert.Equal((false, true), (Row(await f.Get(f.ClubUser).Handle(new(null), default), f).Recorded, Row(await f.Get(f.ClubUser).Handle(new(null), default), f).Prepared));

        var door = new BoxOfficeKey.OfDoor(" " + link.DoorToken.ToLowerInvariant() + " ");
        var seen = await f.BoxOffice(AttendanceFixture.Anonymous).Handle(new(door, Device), default);
        Assert.Equal((true, (string?)null, BoxOfficeStatus.NotOpened, true), (seen.ByDoor, seen.DoorToken, seen.Status, seen.CanOpen));

        // Desde la puerta se abre con lo que preparó el club: los tipos y precios no los cambia.
        var opened = await f.Open(AttendanceFixture.Anonymous).Handle(new(door, [new(null, "Gratis", 0)], Device), default);
        Assert.Equal(BoxOfficeStatus.Open, opened.Status);
        Assert.Equal(["General"], opened.Tickets.Select(t => t.Name));
        var tapped = await f.Entries(AttendanceFixture.Anonymous).Handle(new(door, Device, [Enter(opened.Tickets[0].Id, f.Clock.Now)]), default);
        Assert.Equal((1, 500L), (tapped.BoxOffice.People, tapped.BoxOffice.RevenueCents));

        var closed = await f.Close(AttendanceFixture.Anonymous).Handle(new(door, Device), default);
        Assert.Equal((BoxOfficeStatus.Closed, false), (closed.Status, closed.CanOpen));
        var reopen = await Assert.ThrowsAsync<ConflictException>(() => f.Open(AttendanceFixture.Anonymous).Handle(new(door, null, Device), default));
        Assert.Equal(ErrorCode.AttendanceBoxOfficeClosed, reopen.Code);

        // Volver a abrirla es cosa del club.
        Assert.Equal(BoxOfficeStatus.Open, (await f.Open(f.ClubUser).Handle(new(Club(f), null, Device), default)).Status);
    }

    [Fact]
    public async Task A_door_link_stops_working_when_it_is_replaced_removed_or_two_days_after_the_match()
    {
        var f = new AttendanceFixture();
        var first = (await f.CreateLink(f.ClubUser).Handle(new(f.Today.Id), default)).DoorToken!;
        var second = (await f.CreateLink(f.ClubUser).Handle(new(f.Today.Id), default)).DoorToken!;

        Assert.NotEqual(first, second);
        await AssertInvalid(f, first);
        await AssertInvalid(f, "ABC");

        // El día siguiente al del partido todavía vale, para cuadrar la caja; el otro ya no.
        f.Clock.Now = AttendanceFixture.Start.AddDays(1);
        await f.BoxOffice(AttendanceFixture.Anonymous).Handle(new(new BoxOfficeKey.OfDoor(second), null), default);
        f.Clock.Now = AttendanceFixture.Start.AddDays(2);
        await AssertInvalid(f, second);

        f.Clock.Now = AttendanceFixture.Start;
        await f.RemoveLink(f.ClubUser).Handle(new(f.Today.Id), default);
        await AssertInvalid(f, second);

        // Ni para un partido de hace dos días.
        var past = await Assert.ThrowsAsync<ConflictException>(() => f.CreateLink(f.ClubUser).Handle(new(f.Played.Id), default));
        Assert.Equal(ErrorCode.AttendanceNotMatchDay, past.Code);
    }

    [Fact]
    public async Task A_door_link_needs_the_club_licence_and_the_team_still_in_the_club()
    {
        var f = new AttendanceFixture();
        var token = (await f.CreateLink(f.ClubUser).Handle(new(f.Today.Id), default)).DoorToken!;
        var door = new BoxOfficeKey.OfDoor(token);

        f.Licensed = false;
        var unlicensed = await Assert.ThrowsAsync<ForbiddenException>(() => f.BoxOffice(AttendanceFixture.Anonymous).Handle(new(door, null), default));
        Assert.Equal(ErrorCode.AttendanceLicenseRequired, unlicensed.Code);

        f.Licensed = true;
        f.Club.AddTeam(f.Third.Id, f.Clock.Now);
        f.Club.RemoveTeam(f.Team.Id);
        await AssertInvalid(f, token);
    }

    private static async Task AssertInvalid(AttendanceFixture f, string token)
    {
        var error = await Assert.ThrowsAsync<NotFoundException>(() =>
            f.BoxOffice(AttendanceFixture.Anonymous).Handle(new(new BoxOfficeKey.OfDoor(token), null), default));
        Assert.Equal(ErrorCode.AttendanceDoorLinkInvalid, error.Code);
    }

    private static BoxOfficeKey Club(AttendanceFixture f) => new BoxOfficeKey.OfClub(f.Today.Id);

    private static Task<BoxOfficeDto> Open(AttendanceFixture f) =>
        f.Open(f.ClubUser).Handle(new(Club(f), [new(null, "General", 500), new(null, "Socios", 300)], Device), default);

    private static async Task<string> StampOf(AttendanceFixture f) => (await f.Stamp(f.ClubUser).Handle(new(Club(f)), default)).Stamp;

    private static MatchAttendanceDto Row(ClubAttendanceDto season, AttendanceFixture f) => season.Matches.Single(m => m.MatchId == f.Today.Id);

    private static BoxOfficeOperationInput Enter(Guid? ticketId, DateTimeOffset at) => new(Guid.NewGuid(), BoxOfficeOperationKind.Enter, ticketId, at);

    private static BoxOfficeOperationInput Undo(Guid id, DateTimeOffset at) => new(id, BoxOfficeOperationKind.Undo, null, at);
}
