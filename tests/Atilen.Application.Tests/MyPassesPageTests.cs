using System.Reflection;
using Microsoft.Extensions.Options;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Videos;
using Atilen.Application.Common;
using Atilen.Application.Licensing;
using Atilen.Application.Passes;
using Atilen.Domain.Alerts;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Competitions;
using Atilen.Domain.Licensing;
using Atilen.Domain.Matches;
using Atilen.Domain.Passes;
using Atilen.Domain.Performances;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Videos;

namespace Atilen.Application.Tests;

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
        Assert.False(redeemed.Pass.CanRevoke);

        var pending = given.Passes.Single(p => p.Pass.Id == f.ByCoachPending.Id);
        Assert.Equal(MatchPassStatus.Pending, pending.Pass.Status);
        Assert.Null(pending.Pass.RedeemedBy);
        Assert.True(pending.Pass.CanRevoke);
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

        // Uno canjeado no se revoca, sea de pago o gratis; uno sin canjear, sí.
        Assert.False(given.Passes.Single(p => p.Pass.Id == f.ByClubPaid.Id).Pass.CanRevoke);
        Assert.False(given.Passes.Single(p => p.Pass.Id == f.ByCoachRedeemed.Id).Pass.CanRevoke);
        Assert.True(given.Passes.Single(p => p.Pass.Id == f.ByCoachPending.Id).Pass.CanRevoke);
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

    // El resto del cuerpo técnico (aquí, la segunda entrenadora) ve los pases del partido, pero darlos y revocarlos es del
    // primer entrenador y del club.
    [Fact]
    public async Task The_rest_of_the_staff_sees_the_passes_of_a_match_but_only_the_head_coach_and_the_club_give_or_revoke_them()
    {
        var f = new Fixture();

        var second = await f.List(f.AssistantUser);
        var head = await f.List(f.CoachUser);
        var club = await f.List(f.ClubUser);

        Assert.Equal((false, true, true), (second.CanGive, head.CanGive, club.CanGive));
        Assert.Equal(head.Passes.Select(p => p.Id), second.Passes.Select(p => p.Id));
        Assert.All(second.Passes, p => Assert.False(p.CanRevoke));
        Assert.True(head.Passes.Single(p => p.Id == f.ByCoachPending.Id).CanRevoke);
        Assert.True(club.Passes.Single(p => p.Id == f.ByCoachPending.Id).CanRevoke);

        var give = await Assert.ThrowsAsync<ForbiddenException>(() => f.Create(f.AssistantUser, f.Played, sheet: true));
        var revoke = await Assert.ThrowsAsync<ForbiddenException>(() => f.Revoke(f.AssistantUser, f.ByCoachPending.Id));
        var search = await Assert.ThrowsAsync<ForbiddenException>(() => f.Search(f.AssistantUser, "titan"));
        Assert.Equal([ErrorCode.SquadHeadCoachOnly, ErrorCode.SquadHeadCoachOnly, ErrorCode.SquadHeadCoachOnly], [give.Code, revoke.Code, search.Code]);
        Assert.Empty(f.Added);
        Assert.Equal(MatchPassStatus.Pending, f.ByCoachPending.StatusOn(Now));
    }

    [Fact]
    public async Task The_rest_of_the_staff_still_sees_the_passes_they_gave_but_can_neither_revoke_them_nor_give_more()
    {
        var f = new Fixture();

        var given = await f.Handle<ListGivenPassesHandler, ListGivenPassesQuery, GivenPassesDto>(f.AssistantUser, new());
        var giveable = await f.Handle<ListGiveableMatchesHandler, ListGiveableMatchesQuery, IReadOnlyList<GiveableSquadDto>>(f.AssistantUser, new());

        Assert.False(given.CanGive);
        var pass = Assert.Single(given.Passes);
        Assert.Equal(f.ByOtherCoach.Id, pass.Pass.Id);
        Assert.Equal(MatchPassStatus.Pending, pass.Pass.Status);
        Assert.False(pass.Pass.CanRevoke);
        Assert.Empty(giveable);
    }

    [Fact]
    public async Task Without_a_current_head_coach_only_the_club_gives_passes()
    {
        var f = new Fixture();
        f.Squad.RemoveStaff(f.CoachId, Now.AddDays(-1));

        var second = await Assert.ThrowsAsync<ForbiddenException>(() => f.Create(f.AssistantUser, f.Played, sheet: true));
        Assert.Equal(ErrorCode.SquadHeadCoachOnly, second.Code);
        Assert.False((await f.List(f.AssistantUser)).CanGive);

        var byClub = await f.Create(f.ClubUser, f.Played, sheet: true);
        Assert.Equal(MatchPassStatus.Pending, byClub.Status);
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

    // ---------------------------------------------------------------- Mandar el pase a una cuenta

    [Fact]
    public async Task Looking_for_whom_to_send_a_pass_shows_only_who_the_sender_already_sees_and_never_the_squad_itself()
    {
        var f = new Fixture();
        var lucia = f.AddSquadB();

        Assert.Equal([(PassRecipientKind.Club, f.RivalClub.Id, "Real Titánico", "Club")], Rows(await f.Search(f.CoachUser, "titan")));
        Assert.Equal([(PassRecipientKind.Coach, f.Scout.Id, "Ana Ojeda", "Técnico · Real Titánico")], Rows(await f.Search(f.CoachUser, "ojeda")));
        Assert.Equal([(PassRecipientKind.Player, lucia.Id, "Lucía Prado", "Jugador · CD Vallobín B")], Rows(await f.Search(f.CoachUser, "prado")));
        // Canjeó uno de sus pases: su nombre ya sale en su lista, aunque no tenga perfil público.
        Assert.Equal([(PassRecipientKind.Coach, f.Analyst.Id, "Analista Llanes", "Técnico · canjeó un pase")], Rows(await f.Search(f.CoachUser, "llanes")));

        // Quien ya ve lo interno de la plantilla (su club, su cuerpo técnico y sus jugadores), nunca; ni la propia cuenta.
        Assert.Empty(await f.Search(f.CoachUser, "vallobin"));
        Assert.Empty(await f.Search(f.CoachUser, "prieto"));
        Assert.Empty(await f.Search(f.CoachUser, "blanco"));
        Assert.Empty(await f.Search(f.CoachUser, "pelayo"));
        // Ni lo que hoy no ve: un jugador de otro equipo o un técnico sin perfil con el que no ha tratado.
        Assert.Empty(await f.Search(f.CoachUser, "cuesta"));
        Assert.Empty(await f.Search(f.CoachUser, "sinperfil"));
        Assert.Empty(await f.Search(f.CoachUser, "a"));
    }

    [Fact]
    public async Task The_club_also_finds_who_asked_it_for_access_and_the_players_of_all_its_squads()
    {
        var f = new Fixture();
        var lucia = f.AddSquadB();
        var nora = f.AddPlayer("Nora Cimadevilla");
        f.Requests.Add(MatchPassRequest.Create(f.Squad.Id, f.Team.Id, f.Played.Id, f.Club.Id, nora.UserId, "Nora Cimadevilla (jugador)", true, false, null, Now.AddDays(-1)));

        Assert.Equal([(PassRecipientKind.Player, nora.Id, "Nora Cimadevilla", "Jugador · pidió acceso")], Rows(await f.Search(f.ClubUser, "cimadevilla")));
        Assert.Equal([lucia.Id], (await f.Search(f.ClubUser, "lucia")).Select(r => r.Id));
        // Las solicitudes llegan al club: el técnico no las ve.
        Assert.Empty(await f.Search(f.CoachUser, "cimadevilla"));

        var outsider = await Assert.ThrowsAsync<ForbiddenException>(() => f.Search(f.RivalClubUser, "lucia"));
        Assert.Equal(ErrorCode.SquadManagersOnly, outsider.Code);
    }

    [Fact]
    public async Task A_pass_sent_to_an_account_waits_in_its_to_redeem_with_an_alert_and_says_for_whom_it_is()
    {
        var f = new Fixture();

        var sent = await f.Send(f.CoachUser, PassRecipientKind.Club, f.RivalClub.Id);

        var pass = f.Added.Single(p => p.Id == sent.Id);
        Assert.Equal(f.RivalClub.UserId, pass.ForUserId);
        Assert.Null(pass.RequestId);
        Assert.Equal("Real Titánico", sent.ForAccount);
        Assert.False(sent.FromRequest);

        var alert = Assert.Single(f.Alerts);
        Assert.Equal((AlertKind.PassReceived, f.RivalClub.Id, "/mis-pases?tab=por-canjear"), (alert.Kind, alert.ClubId!.Value, alert.Link));
        Assert.StartsWith("Iván Prieto (CD Vallobín) te manda un pase para ver el acta interna del CD Vallobín - Real Titánico.", alert.Message);

        var mine = await f.Handle<ListMyPassesHandler, ListMyPassesQuery, MyPassesDto>(f.RivalClubUser, new());
        var waiting = Assert.Single(mine.ToRedeem);
        Assert.Equal((sent.Id, false, "Iván Prieto", MatchPassStatus.Pending), (waiting.Id, waiting.FromRequest, waiting.SentByCoach, waiting.Status));

        var given = await f.Handle<ListGivenPassesHandler, ListGivenPassesQuery, GivenPassesDto>(f.CoachUser, new());
        Assert.Equal("Real Titánico", given.Passes.Single(p => p.Pass.Id == sent.Id).Pass.ForAccount);
    }

    [Fact]
    public async Task The_redeem_page_tells_only_the_account_it_was_sent_to_which_coach_sent_it()
    {
        var f = new Fixture();
        var byCoach = await f.Send(f.CoachUser, PassRecipientKind.Club, f.RivalClub.Id);
        var byClub = await f.Send(f.ClubUser, PassRecipientKind.Coach, f.Scout.Id);
        var scoutUser = new User(AccountType.Coach, CoachId: f.Scout.Id) { UserId = f.Scout.UserId };

        var forRival = await f.Preview(f.RivalClubUser, byCoach.Code);
        Assert.Equal(("Iván Prieto", "CD Vallobín", false), (forRival.SentByCoach, forRival.ClubName, forRival.ForSomeoneElse));

        var forAnother = await f.Preview(f.ClubUser, byCoach.Code);
        Assert.Null(forAnother.SentByCoach);
        Assert.True(forAnother.ForSomeoneElse);

        Assert.Null((await f.Preview(scoutUser, byClub.Code)).SentByCoach);
        Assert.Null((await f.Preview(f.RivalClubUser, f.ByCoachPending.Code)).SentByCoach);
    }

    [Fact]
    public async Task Only_the_account_it_was_sent_to_redeems_it_and_redeeming_closes_its_alert()
    {
        var f = new Fixture();
        var lucia = f.AddSquadB();
        var luciaUser = new User(AccountType.Player, PlayerId: lucia.Id) { UserId = lucia.UserId };

        var sent = await f.Send(f.ClubUser, PassRecipientKind.Player, lucia.Id);
        Assert.Equal("Lucía Prado (jugador)", sent.ForAccount);
        Assert.StartsWith("CD Vallobín te manda un pase", Assert.Single(f.Alerts).Message);

        var someoneElse = await Assert.ThrowsAsync<DomainException>(() => f.Redeem(f.RivalClubUser, sent.Code));
        Assert.Equal(ErrorCode.PassNotForYou, someoneElse.Code);
        Assert.False(f.Alerts[0].IsResolved);

        var redeemed = await f.Redeem(luciaUser, sent.Code);

        Assert.Equal(sent.Id, redeemed.Id);
        Assert.Equal("Lucía Prado (jugador)", f.Added.Single(p => p.Id == sent.Id).RedeemedByName);
        Assert.True(f.Alerts[0].IsResolved);
    }

    [Fact]
    public async Task Revoking_a_sent_pass_closes_its_alert()
    {
        var f = new Fixture();
        var sent = await f.Send(f.CoachUser, PassRecipientKind.Coach, f.Scout.Id);

        var passes = await f.Revoke(f.CoachUser, sent.Id);

        Assert.Equal(MatchPassStatus.Revoked, passes.Passes.Single(p => p.Id == sent.Id).Status);
        Assert.True(Assert.Single(f.Alerts).IsResolved);
    }

    [Fact]
    public async Task A_redeemed_pass_paid_or_free_cannot_be_revoked_by_the_club_nor_by_its_coach_but_a_pending_one_can()
    {
        var f = new Fixture();

        foreach (var user in new[] { f.ClubUser, f.CoachUser })
            foreach (var redeemed in new[] { f.ByClubPaid, f.ByCoachRedeemed })
                Assert.Equal(ErrorCode.PassRedeemedCannotRevoke, (await Assert.ThrowsAsync<DomainException>(() => f.Revoke(user, redeemed.Id))).Code);
        Assert.False(f.ByClubPaid.IsRevoked);
        Assert.False(f.ByCoachRedeemed.IsRevoked);
        Assert.True(f.ByCoachRedeemed.Grants(f.Analyst.UserId));

        var passes = await f.Revoke(f.CoachUser, f.ByCoachPending.Id);

        Assert.Equal(MatchPassStatus.Revoked, passes.Passes.Single(p => p.Id == f.ByCoachPending.Id).Status);
        Assert.False(passes.Passes.Single(p => p.Id == f.ByCoachPending.Id).CanRevoke);
        Assert.False(passes.Passes.Single(p => p.Id == f.ByClubPaid.Id).CanRevoke);
        Assert.False(passes.Passes.Single(p => p.Id == f.ByCoachRedeemed.Id).CanRevoke);
    }

    [Fact]
    public async Task A_pass_is_not_sent_to_whoever_already_sees_the_squad_nor_to_an_account_the_search_does_not_show()
    {
        var f = new Fixture();

        foreach (var (kind, id) in new[] { (PassRecipientKind.Club, f.Club.Id), (PassRecipientKind.Coach, f.OtherCoachId), (PassRecipientKind.Player, f.Member.Id) })
            Assert.Equal(ErrorCode.PassRecipientInside, (await Assert.ThrowsAsync<ConflictException>(() => f.Send(f.CoachUser, kind, id))).Code);

        foreach (var (kind, id) in new[] { (PassRecipientKind.Player, f.RivalPlayer.Id), (PassRecipientKind.Coach, f.NoProfile.Id), (PassRecipientKind.Club, Guid.NewGuid()) })
            Assert.Equal(ErrorCode.PassRecipientNotAllowed, (await Assert.ThrowsAsync<ConflictException>(() => f.Send(f.CoachUser, kind, id))).Code);

        Assert.Empty(f.Added);
        Assert.Empty(f.Alerts);
    }

    private static IEnumerable<(PassRecipientKind, Guid, string, string)> Rows(IReadOnlyList<PassRecipientDto> found) =>
        found.Select(r => (r.Kind, r.Id, r.Name, r.Detail));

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
        public User AssistantUser { get; }
        public User ClubUser { get; }
        public User RivalClubUser { get; }
        public MatchPass ByCoachRedeemed { get; }
        public MatchPass ByCoachPending { get; }
        public MatchPass ByOtherCoach { get; }
        public MatchPass ByClubPaid { get; }
        public MatchPass RivalPass { get; }
        public Team TeamB { get; } = Team.Create("CD Vallobín B", "VAB", null);

        // Pelayo, de la plantilla del partido; Rubén, del rival. Los dos con cuenta.
        public Player Member { get; }
        public Player RivalPlayer { get; }

        // Ana, técnica del rival con perfil (canjeó su nombramiento); Pedro, sin perfil ni trato; el analista canjeó un pase
        // del técnico.
        public Coach Scout { get; }
        public Coach NoProfile { get; }
        public Coach Analyst { get; }
        public List<MatchPass> Added { get; } = [];
        public List<MatchPassRequest> Requests { get; } = [];
        public List<Alert> Alerts { get; } = [];
        private readonly List<MatchPass> _passes = [];
        private readonly List<PlayerMatchPerformance> _performances = [];
        private readonly List<MatchVideo> _videos = [];
        private readonly List<Coach> _coaches = [];
        private readonly List<Player> _players = [];
        private readonly List<Squad> _squads = [];
        private readonly List<CoachAppointment> _appointments = [];
        private readonly Guid _seasonId;

        public Fixture()
        {
            var coach = Coach.Register(Guid.NewGuid(), "Iván Prieto", Now);
            var otherCoach = Coach.Register(Guid.NewGuid(), "Marta Blanco", Now);
            Scout = Coach.Register(Guid.NewGuid(), "Ana Ojeda", Now);
            NoProfile = Coach.Register(Guid.NewGuid(), "Pedro Sinperfil", Now);
            Analyst = Coach.Register(Guid.NewGuid(), "Analista Llanes", Now);
            _coaches.AddRange([coach, otherCoach, Scout, NoProfile, Analyst]);
            CoachId = coach.Id;
            OtherCoachId = otherCoach.Id;
            ClubUser = new User(AccountType.Club);
            RivalClubUser = new User(AccountType.Club);
            Club = Club.Register(ClubUser.UserId!.Value, "CD Vallobín", Now);
            RivalClub = Club.Register(RivalClubUser.UserId!.Value, "Real Titánico", Now);
            ClubUser = ClubUser with { ClubId = Club.Id };
            RivalClubUser = RivalClubUser with { ClubId = RivalClub.Id };
            CoachUser = new User(AccountType.Coach, CoachId: CoachId);
            AssistantUser = new User(AccountType.Coach, CoachId: OtherCoachId) { UserId = otherCoach.UserId };
            Club.AddTeam(Team.Id, Now);
            RivalClub.AddTeam(Rival.Id, Now);

            var season = Competition.AddSeason("2026/2027", new(2026, 8, 1), new(2027, 6, 30), null);
            Competition.MarkCurrent(season.Id);
            _seasonId = season.Id;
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
            _squads.AddRange([Squad, RivalSquad]);

            Member = AddPlayer("Pelayo Fernández");
            Squad.LinkPlayer(forward.Id, Member.Id);
            RivalPlayer = AddPlayer("Rubén Cuesta");
            RivalSquad.LinkPlayer(RivalSquad.AddPlayer("Rubén Cuesta", Position.Defender, null, null, Now.AddDays(-30)).Id, RivalPlayer.Id);

            var today = Squad.Today(Now);
            _appointments.AddRange([
                Appointment(RivalClub, Rival, Scout, today),
                Appointment(Club, Team, coach, today),
                Appointment(Club, Team, otherCoach, today)]);

            ByCoachRedeemed = Give(Squad, Played, Club, coachId: CoachId, price: 0, at: Now.AddDays(-2));
            ByCoachRedeemed.Redeem(Analyst.UserId, "Analista del Llanes (técnico)", Now.AddDays(-1));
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

        // Otra plantilla del club, la del filial, con el mismo técnico y una jugadora con cuenta.
        public Player AddSquadB()
        {
            Club.AddTeam(TeamB.Id, Now);
            var squadB = Squad.Open(TeamB.Id, _seasonId, Now.AddDays(-30));
            squadB.AddStaff(CoachId, StaffRole.HeadCoach, Now.AddDays(-30));
            var lucia = AddPlayer("Lucía Prado");
            squadB.LinkPlayer(squadB.AddPlayer("Lucía Prado", Position.Midfielder, null, null, Now.AddDays(-30)).Id, lucia.Id);
            _squads.Add(squadB);
            return lucia;
        }

        public Player AddPlayer(string name)
        {
            var player = Player.Register(Guid.NewGuid(), name, Position.Midfielder, null, Now);
            _players.Add(player);
            return player;
        }

        private static CoachAppointment Appointment(Club club, Team team, Coach coach, DateOnly today)
        {
            var appointment = CoachAppointment.Create(club.Id, team.Id, Guid.NewGuid(), coach.DisplayName, null, StaffRole.HeadCoach,
                today.AddDays(-30), today.AddDays(200), Now.AddDays(-30));
            appointment.Redeem(coach.Id, Now.AddDays(-29));
            return appointment;
        }

        public async Task<MatchPassDto> Create(ICurrentUser user, Match match, bool sheet, bool video = false) =>
            await Build<CreateMatchPassHandler>(user).Handle(new(Squad.Id, match.Id, sheet, video, false, 0, null), default);

        public Task<MatchPassesDto> List(ICurrentUser user) =>
            Handle<ListMatchPassesHandler, ListMatchPassesQuery, MatchPassesDto>(user, new(Squad.Id, Played.Id));

        public Task<IReadOnlyList<PassRecipientDto>> Search(ICurrentUser user, string q) =>
            Handle<SearchPassRecipientsHandler, SearchPassRecipientsQuery, IReadOnlyList<PassRecipientDto>>(user, new(Squad.Id, q));

        public Task<MatchPassDto> Send(ICurrentUser user, PassRecipientKind kind, Guid id) =>
            Build<CreateMatchPassHandler>(user).Handle(new(Squad.Id, Played.Id, true, false, false, 0, null, new PassRecipientRef(kind, id)), default);

        public Task<MyPassDto> Redeem(ICurrentUser user, string code) =>
            Build<RedeemPassHandler>(user).Handle(new RedeemPassCommand(code), default);

        public Task<PassPreviewDto> Preview(ICurrentUser user, string code) =>
            Handle<GetPassByCodeHandler, GetPassByCodeQuery, PassPreviewDto>(user, new GetPassByCodeQuery(code));

        public Task<MatchPassesDto> Revoke(ICurrentUser user, Guid passId) =>
            Build<RevokeMatchPassHandler>(user).Handle(new RevokeMatchPassCommand(Squad.Id, Played.Id, passId), default);

        public Task<TResult> Handle<THandler, TQuery, TResult>(ICurrentUser user, TQuery query)
            where THandler : Abstractions.Messaging.IQueryHandler<TQuery, TResult>
            where TQuery : Abstractions.Messaging.IQuery<TResult> =>
            Build<THandler>(user).Handle(query, default);

        // Cada dependencia por su tipo, como en las demás pruebas de los pases: una nueva que falte aquí hace fallar la
        // prueba al montarla.
        private THandler Build<THandler>(ICurrentUser user)
        {
            var squads = _squads;
            var clubs = new[] { Club, RivalClub };
            var matches = new[] { Played, Earlier, Upcoming };
            var teams = new[] { Team, Rival, TeamB };
            var services = new Dictionary<Type, object>
            {
                [typeof(ICurrentUser)] = user,
                [typeof(IMatchPassStore)] = Stub<IMatchPassStore>((method, args) => method switch
                {
                    nameof(IMatchPassStore.GetByIdAsync) => Task.FromResult(_passes.FirstOrDefault(p => p.Id == (Guid)args![0]!)),
                    nameof(IMatchPassStore.GetByCodeAsync) => Task.FromResult(_passes.FirstOrDefault(p => p.Code == (string)args![0]!)),
                    nameof(IMatchPassStore.GetBySquadMatchAsync) => Task.FromResult<IReadOnlyList<MatchPass>>(
                        _passes.Where(p => p.SquadId == (Guid)args![0]! && p.MatchId == (Guid)args[1]!).ToList()),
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
                    nameof(IClubStore.GetAllAsync) => Task.FromResult<IReadOnlyList<Club>>(clubs),
                    nameof(IClubStore.GetByUserIdAsync) => Task.FromResult(clubs.FirstOrDefault(c => c.UserId == (Guid)args![0]!)),
                    nameof(IClubStore.GetByUserIdsAsync) => Task.FromResult<IReadOnlyList<Club>>(clubs.Where(c => ((IEnumerable<Guid>)args![0]!).Contains(c.UserId)).ToList()),
                    nameof(IClubStore.GetByTeamAsync) => Task.FromResult(clubs.FirstOrDefault(c => c.Manages((Guid)args![0]!))),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ICoachStore)] = Stub<ICoachStore>((method, args) => method switch
                {
                    nameof(ICoachStore.GetByIdAsync) => Task.FromResult(_coaches.FirstOrDefault(c => c.Id == (Guid)args![0]!)),
                    nameof(ICoachStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Coach>>(_coaches.Where(c => ((IEnumerable<Guid>)args![0]!).Contains(c.Id)).ToList()),
                    nameof(ICoachStore.GetByUserIdAsync) => Task.FromResult(_coaches.FirstOrDefault(c => c.UserId == (Guid)args![0]!)),
                    nameof(ICoachStore.GetByUserIdsAsync) => Task.FromResult<IReadOnlyList<Coach>>(_coaches.Where(c => ((IEnumerable<Guid>)args![0]!).Contains(c.UserId)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IPlayerStore)] = Stub<IPlayerStore>((method, args) => method switch
                {
                    nameof(IPlayerStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Player>>(_players.Where(p => ((IEnumerable<Guid>)args![0]!).Contains(p.Id)).ToList()),
                    nameof(IPlayerStore.GetByUserIdAsync) => Task.FromResult(_players.FirstOrDefault(p => p.UserId == (Guid)args![0]!)),
                    nameof(IPlayerStore.GetByUserIdsAsync) => Task.FromResult<IReadOnlyList<Player>>(_players.Where(p => ((IEnumerable<Guid>)args![0]!).Contains(p.UserId)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ICoachAppointmentStore)] = Stub<ICoachAppointmentStore>((method, _) => method switch
                {
                    nameof(ICoachAppointmentStore.GetRedeemedAsync) => Task.FromResult<IReadOnlyList<CoachAppointment>>(
                        _appointments.Where(a => a.CoachId != null && (a.RevokedAt == null || a.RevokedAt > a.RedeemedAt)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IAlertStore)] = Stub<IAlertStore>((method, args) => method switch
                {
                    nameof(IAlertStore.Add) => RecordAlert((Alert)args![0]!),
                    nameof(IAlertStore.GetAllByKeyPrefixAsync) => Task.FromResult<IReadOnlyList<Alert>>(
                        Alerts.Where(a => a.Key.StartsWith((string)args![0]!, StringComparison.Ordinal)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ILicenseGate)] = Stub<ILicenseGate>((method, _) => method switch
                {
                    nameof(ILicenseGate.StatusForTeamAsync) => Task.FromResult(LicenseStatus.Active),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(IPaymentGateway)] = Stub<IPaymentGateway>((method, _) => throw new NotSupportedException(method)),
                [typeof(IPassSaleStore)] = Stub<IPassSaleStore>((method, _) => throw new NotSupportedException(method)),
                [typeof(IPassTransactionStore)] = Stub<IPassTransactionStore>((method, _) => throw new NotSupportedException(method)),
                [typeof(IMatchStore)] = Stub<IMatchStore>((method, args) => method switch
                {
                    nameof(IMatchStore.GetByIdAsync) => Task.FromResult(matches.FirstOrDefault(m => m.Id == (Guid)args![0]!)),
                    nameof(IMatchStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Match>>(matches.Where(m => ((IEnumerable<Guid>)args![0]!).Contains(m.Id)).ToList()),
                    nameof(IMatchStore.GetTeamMatchesAsync) => Task.FromResult<IReadOnlyList<Match>>(matches.Where(m => m.SeasonId == (Guid)args![0]! && m.Involves((Guid)args[1]!)).ToList()),
                    _ => throw new NotSupportedException(method),
                }),
                [typeof(ITeamStore)] = Stub<ITeamStore>((method, args) => method switch
                {
                    nameof(ITeamStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Team>>(teams.Where(t => ((IEnumerable<Guid>)args![0]!).Contains(t.Id)).ToList()),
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
                    nameof(IMatchPassRequestStore.GetByClubAsync) => Task.FromResult<IReadOnlyList<MatchPassRequest>>(Requests.Where(r => r.ClubId == (Guid)args![0]!).ToList()),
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
            _passes.Add(pass);
            return null;
        }

        private object? RecordAlert(Alert alert)
        {
            Alerts.Add(alert);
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
