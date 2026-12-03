using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Reschedules;
using TercerTiempo.Domain.Squads;

namespace TercerTiempo.Domain.Tests;

public class MatchRescheduleTests
{
    private static readonly DateTimeOffset Now = TestData.Now;

    private static readonly RescheduleActor HomeClub =
        new(TestData.HomeTeamId, Guid.NewGuid(), null, Guid.NewGuid(), "CD Vallobín");

    private static readonly RescheduleActor AwayCoach =
        new(TestData.AwayTeamId, null, Guid.NewGuid(), Guid.NewGuid(), "Míster González", StaffRole.HeadCoach);

    private static readonly RescheduleActor AwayClub =
        new(TestData.AwayTeamId, Guid.NewGuid(), null, Guid.NewGuid(), "UD Llanera");

    private static (Match Match, MatchReschedule Reschedule, DateTimeOffset Proposed) Opened()
    {
        var match = TestData.ScheduledMatch();
        var proposed = match.KickoffAt.AddDays(1);
        return (match, MatchReschedule.Open(match, HomeClub, proposed, "Tenemos cinco lesionados", Now), proposed);
    }

    private static (Match Match, MatchReschedule Reschedule, DateTimeOffset Agreed) Agreed()
    {
        var (match, reschedule, proposed) = Opened();
        reschedule.Accept(AwayCoach, reschedule.CurrentProposal!.Id, Now.AddHours(1));
        return (match, reschedule, proposed);
    }

    [Fact]
    public void Opening_puts_the_first_proposal_on_the_table_for_the_other_team()
    {
        var (match, reschedule, proposed) = Opened();

        Assert.Equal(RescheduleStatus.Negotiating, reschedule.Status);
        Assert.True(reschedule.IsOpen);
        Assert.Equal(TestData.HomeTeamId, reschedule.RequestedByTeamId);
        Assert.Equal(TestData.AwayTeamId, reschedule.RespondingTeamId);
        Assert.Equal(match.KickoffAt, reschedule.OriginalKickoffAt);
        Assert.Equal(TestData.AwayTeamId, reschedule.AwaitingTeamId);
        var entry = Assert.Single(reschedule.Entries);
        Assert.Equal(RescheduleEntryKind.Proposal, entry.Kind);
        Assert.Equal(proposed, entry.KickoffAt);
        Assert.Equal("Tenemos cinco lesionados", entry.Text);
        Assert.Equal("CD Vallobín", entry.AuthorName);
        Assert.Null(entry.AuthorStaffRole);
    }

    [Fact]
    public void Only_upcoming_or_postponed_matches_can_be_rescheduled()
    {
        var started = Match.Schedule(TestData.SeasonId, 3, TestData.HomeTeamId, TestData.AwayTeamId, Now.AddMinutes(-1), null, null);
        var postponed = TestData.ScheduledMatch();
        postponed.Postpone();

        var played = Assert.Throws<DomainException>(() => MatchReschedule.Open(TestData.PlayedMatch(), HomeClub, Now.AddDays(2), null, Now));
        var inPlay = Assert.Throws<DomainException>(() => MatchReschedule.Open(started, HomeClub, Now.AddDays(2), null, Now));

        Assert.Equal(ErrorCode.RescheduleMatchNotUpcoming, played.Code);
        Assert.Equal(ErrorCode.RescheduleMatchNotUpcoming, inPlay.Code);
        Assert.True(MatchReschedule.CanBeRequested(postponed, Now));
        Assert.Equal(RescheduleStatus.Negotiating, MatchReschedule.Open(postponed, AwayClub, Now.AddDays(10), null, Now).Status);
    }

    [Fact]
    public void A_team_outside_the_match_cannot_open_one()
    {
        var outsider = new RescheduleActor(Guid.NewGuid(), Guid.NewGuid(), null, null, "Otro club");

        var error = Assert.Throws<DomainException>(() => MatchReschedule.Open(TestData.ScheduledMatch(), outsider, Now.AddDays(6), null, Now));

        Assert.Equal(ErrorCode.MatchTeamNotInvolved, error.Code);
    }

    [Fact]
    public void The_new_time_must_be_ahead_not_too_far_and_not_the_current_one()
    {
        var match = TestData.ScheduledMatch();

        var past = Assert.Throws<DomainException>(() => MatchReschedule.Open(match, HomeClub, Now.AddMinutes(-5), null, Now));
        var far = Assert.Throws<DomainException>(() => MatchReschedule.Open(match, HomeClub, Now.AddDays(MatchReschedule.MaxDaysAhead + 1), null, Now));
        var same = Assert.Throws<DomainException>(() => MatchReschedule.Open(match, HomeClub, match.KickoffAt.AddSeconds(30), null, Now));

        Assert.Equal(ErrorCode.RescheduleTimeInPast, past.Code);
        Assert.Equal(ErrorCode.RescheduleTimeTooFar, far.Code);
        Assert.Equal(ErrorCode.RescheduleSameTime, same.Code);
    }

    [Fact]
    public void A_counter_proposal_becomes_the_one_on_the_table_and_turns_who_answers()
    {
        var (match, reschedule, _) = Opened();
        var counter = match.KickoffAt.AddDays(2);

        var entry = reschedule.Propose(match, AwayCoach, counter, "Mejor el domingo", Now.AddHours(1));

        Assert.Equal(entry.Id, reschedule.CurrentProposal!.Id);
        Assert.Equal(TestData.HomeTeamId, reschedule.AwaitingTeamId);
        Assert.Equal(StaffRole.HeadCoach, entry.AuthorStaffRole);
        Assert.Equal(2, entry.Sequence);
    }

    [Fact]
    public void Nobody_accepts_their_own_proposal()
    {
        var (_, reschedule, _) = Opened();

        var error = Assert.Throws<DomainException>(() => reschedule.Accept(HomeClub, reschedule.CurrentProposal!.Id, Now.AddHours(1)));

        Assert.Equal(ErrorCode.RescheduleOwnProposal, error.Code);
        Assert.Equal(RescheduleStatus.Negotiating, reschedule.Status);
    }

    [Fact]
    public void Accepting_an_older_proposal_fails_when_a_new_one_arrived()
    {
        var (match, reschedule, _) = Opened();
        var first = reschedule.CurrentProposal!.Id;
        reschedule.Propose(match, HomeClub, match.KickoffAt.AddDays(3), "Mejor así", Now.AddMinutes(10));

        var error = Assert.Throws<DomainException>(() => reschedule.Accept(AwayCoach, first, Now.AddHours(1)));

        Assert.Equal(ErrorCode.RescheduleProposalChanged, error.Code);
    }

    [Fact]
    public void Accepting_the_other_teams_proposal_leaves_the_agreement_ready()
    {
        var (_, reschedule, agreed) = Agreed();

        Assert.Equal(RescheduleStatus.Agreed, reschedule.Status);
        Assert.True(reschedule.IsOpen);
        Assert.Equal(agreed, reschedule.AgreedKickoffAt);
        Assert.Equal(Now.AddHours(1), reschedule.AgreedAt);
        Assert.Null(reschedule.CurrentProposal);
        Assert.Null(reschedule.AwaitingTeamId);
        Assert.Equal(RescheduleEntryKind.Accepted, reschedule.Entries.Last().Kind);
    }

    [Fact]
    public void A_proposal_whose_time_already_passed_cannot_be_accepted()
    {
        var match = Match.Schedule(TestData.SeasonId, 4, TestData.HomeTeamId, TestData.AwayTeamId, Now.AddDays(5), null, null);
        var reschedule = MatchReschedule.Open(match, HomeClub, Now.AddHours(2), null, Now);

        var error = Assert.Throws<DomainException>(() => reschedule.Accept(AwayCoach, reschedule.CurrentProposal!.Id, Now.AddHours(3)));

        Assert.Equal(ErrorCode.RescheduleProposalPast, error.Code);
    }

    [Fact]
    public void Ending_withdraws_for_who_asked_and_declines_for_the_other()
    {
        var (_, withdrawn, _) = Opened();
        var (_, declined, _) = Opened();

        withdrawn.End(HomeClub, null, Now.AddHours(1));
        declined.End(AwayClub, "Nos viene imposible", Now.AddHours(1));

        Assert.Equal(RescheduleStatus.Withdrawn, withdrawn.Status);
        Assert.Equal(RescheduleStatus.Declined, declined.Status);
        Assert.False(declined.IsOpen);
        Assert.Equal(Now.AddHours(1), declined.ClosedAt);
        Assert.Equal("Nos viene imposible", declined.Entries.Last().Text);
    }

    [Fact]
    public void Nothing_more_happens_on_a_closed_request()
    {
        var (match, reschedule, _) = Opened();
        reschedule.End(AwayClub, null, Now.AddHours(1));

        var propose = Assert.Throws<DomainException>(() => reschedule.Propose(match, HomeClub, match.KickoffAt.AddDays(3), null, Now.AddHours(2)));
        var say = Assert.Throws<DomainException>(() => reschedule.Say(HomeClub, "¿Seguro?", Now.AddHours(2)));

        Assert.Equal(ErrorCode.RescheduleClosed, propose.Code);
        Assert.Equal(ErrorCode.RescheduleClosed, say.Code);
    }

    [Fact]
    public void An_agreement_cannot_be_renegotiated_only_cancelled()
    {
        var (match, reschedule, _) = Agreed();

        var propose = Assert.Throws<DomainException>(() => reschedule.Propose(match, HomeClub, match.KickoffAt.AddDays(3), null, Now.AddHours(2)));
        var end = Assert.Throws<DomainException>(() => reschedule.End(HomeClub, null, Now.AddHours(2)));
        reschedule.Cancel(AwayClub, "La federación no lo admite", Now.AddHours(2));

        Assert.Equal(ErrorCode.RescheduleAlreadyAgreed, propose.Code);
        Assert.Equal(ErrorCode.RescheduleAlreadyAgreed, end.Code);
        Assert.Equal(RescheduleStatus.Cancelled, reschedule.Status);
        Assert.False(reschedule.IsOpen);
    }

    [Fact]
    public void Cancelling_needs_an_agreement()
    {
        var (_, reschedule, _) = Opened();

        var error = Assert.Throws<DomainException>(() => reschedule.Cancel(AwayClub, null, Now.AddHours(1)));

        Assert.Equal(ErrorCode.RescheduleNotAgreed, error.Code);
    }

    [Fact]
    public void Messages_go_both_ways_while_open_and_keep_the_proposal_on_the_table()
    {
        var (_, reschedule, _) = Opened();
        var proposal = reschedule.CurrentProposal!.Id;

        reschedule.Say(AwayCoach, "Lo consulto con la plantilla", Now.AddMinutes(5));
        reschedule.Say(HomeClub, "Gracias", Now.AddMinutes(6));

        Assert.Equal(proposal, reschedule.CurrentProposal!.Id);
        Assert.Equal(3, reschedule.Entries.Count);
        Assert.Equal(Now.AddMinutes(6), reschedule.UpdatedAt);
    }

    [Fact]
    public void An_agreement_goes_to_the_federation_only_once()
    {
        var (_, reschedule, agreed) = Agreed();

        var sent = reschedule.MarkSentToFederation(AwayCoach, "competicion@federacion.es", Now.AddHours(1));
        var again = Assert.Throws<DomainException>(() => reschedule.MarkPresented(HomeClub, Now.AddHours(2)));

        Assert.Equal(RescheduleEntryKind.SentToFederation, sent.Kind);
        Assert.Equal(agreed, sent.KickoffAt);
        Assert.Equal("competicion@federacion.es", reschedule.FederationSentTo);
        Assert.Equal(ErrorCode.RescheduleAlreadySent, again.Code);
    }

    [Fact]
    public void Presenting_it_by_hand_marks_it_sent_without_an_address()
    {
        var (_, reschedule, _) = Agreed();

        reschedule.MarkPresented(HomeClub, Now.AddHours(2));

        Assert.Equal(Now.AddHours(2), reschedule.FederationSentAt);
        Assert.Null(reschedule.FederationSentTo);
        Assert.Equal(RescheduleEntryKind.MarkedSent, reschedule.Entries.Last().Kind);
    }

    [Fact]
    public void It_is_applied_when_the_league_calendar_publishes_the_agreed_time()
    {
        var (match, reschedule, agreed) = Agreed();
        match.Reschedule(agreed);

        Assert.Equal(RescheduleStatus.Applied, reschedule.StatusFor(match, Now.AddDays(1)));
        Assert.Equal(RescheduleStatus.Agreed, reschedule.Status);

        var entry = reschedule.Refresh(match, Now.AddDays(1));

        Assert.Equal(RescheduleStatus.Applied, reschedule.Status);
        Assert.Equal(RescheduleEntryKind.Applied, entry!.Kind);
        Assert.Null(entry.TeamId);
        Assert.Null(reschedule.Refresh(match, Now.AddDays(1)));
    }

    [Fact]
    public void A_postponed_match_with_the_old_date_does_not_count_as_applied()
    {
        var match = TestData.ScheduledMatch();
        match.Postpone();
        var reschedule = MatchReschedule.Open(match, HomeClub, match.KickoffAt, null, Now);
        reschedule.Accept(AwayClub, reschedule.CurrentProposal!.Id, Now.AddHours(1));

        Assert.Null(reschedule.Refresh(match, Now.AddHours(2)));

        match.Reschedule(match.KickoffAt);
        reschedule.Refresh(match, Now.AddHours(3));

        Assert.Equal(RescheduleStatus.Applied, reschedule.Status);
    }

    [Fact]
    public void A_match_played_at_the_agreed_time_counts_as_applied()
    {
        var (match, reschedule, agreed) = Agreed();
        match.Reschedule(agreed);
        match.RecordResult(1, 1, agreed.AddHours(2));

        reschedule.Refresh(match, agreed.AddHours(5));

        Assert.Equal(RescheduleStatus.Applied, reschedule.Status);
    }

    [Fact]
    public void It_expires_when_the_match_kicks_off_at_the_old_time()
    {
        var (match, reschedule, _) = Opened();

        var entry = reschedule.Refresh(match, match.KickoffAt.AddMinutes(1));

        Assert.Equal(RescheduleStatus.Expired, reschedule.Status);
        Assert.Equal(RescheduleEntryKind.Expired, entry!.Kind);
    }

    [Fact]
    public void It_expires_when_the_match_is_cancelled_even_with_an_agreement()
    {
        var (match, reschedule, agreed) = Agreed();
        match.Reschedule(agreed);
        match.Cancel();

        reschedule.Refresh(match, Now.AddHours(2));

        Assert.Equal(RescheduleStatus.Expired, reschedule.Status);
    }

    [Fact]
    public void An_agreement_never_published_expires_some_hours_after_its_time()
    {
        var match = TestData.ScheduledMatch();
        match.Postpone();
        var reschedule = MatchReschedule.Open(match, HomeClub, Now.AddDays(10), null, Now);
        reschedule.Accept(AwayClub, reschedule.CurrentProposal!.Id, Now.AddHours(1));

        Assert.Null(reschedule.Refresh(match, Now.AddDays(10).Add(MatchReschedule.AgreedGrace).AddMinutes(-1)));
        reschedule.Refresh(match, Now.AddDays(10).Add(MatchReschedule.AgreedGrace));

        Assert.Equal(RescheduleStatus.Expired, reschedule.Status);
    }

    [Fact]
    public void Someone_without_a_club_or_coach_identity_cannot_act()
    {
        var (_, reschedule, _) = Opened();
        var nobody = new RescheduleActor(TestData.AwayTeamId, null, null, Guid.NewGuid(), "Jugador");

        var error = Assert.Throws<DomainException>(() => reschedule.Say(nobody, "Hola", Now.AddMinutes(1)));

        Assert.Equal(ErrorCode.RescheduleNotAllowed, error.Code);
    }
}
