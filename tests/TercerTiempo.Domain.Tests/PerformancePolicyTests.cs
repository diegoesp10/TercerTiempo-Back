using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Players;

namespace TercerTiempo.Domain.Tests;

public class PerformancePolicyTests
{
    [Fact]
    public void Staff_can_record_a_sheet_line_on_a_played_match()
    {
        var (squad, coachId) = TestData.NewSquad();
        var entry = squad.AddPlayer("Pelayo Fernández", Position.Forward, 9, null, TestData.Now);
        var match = TestData.PlayedMatch();

        var line = PlayerMatchPerformance.Record(squad, entry, match, SquadEditor.Coach(coachId), TestData.ValidStats(), TestData.Now);

        Assert.Equal(squad.Id, line.SquadId);
        Assert.Equal(entry.Id, line.SquadPlayerId);
        Assert.Equal(match.Id, line.MatchId);
        Assert.Equal(TestData.HomeTeamId, line.TeamId);
        Assert.Equal(TestData.SeasonId, line.SeasonId);
        Assert.Equal(coachId, line.RecordedByCoachId);
        Assert.Equal(1, line.GoalContributions);
        // Delantero que marca en una victoria 2-1: 6,0 + 1,2 ataque + 0,15 creación + 0,28 defensa + 0,4 resultado.
        Assert.Equal(8.0, line.Rating);
        Assert.Equal(TestData.Now, line.LoggedAt);
    }

    [Fact]
    public void Outsiders_cannot_record_the_sheet()
    {
        var (squad, _) = TestData.NewSquad();
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, TestData.PlayedMatch(), SquadEditor.Coach(Guid.NewGuid()), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void Former_staff_cannot_record_the_sheet()
    {
        var (squad, _) = TestData.NewSquad();
        var assistant = Guid.NewGuid();
        squad.AddStaff(assistant, Domain.Squads.StaffRole.AssistantCoach, TestData.Now);
        squad.RemoveStaff(assistant, TestData.Now);
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, TestData.PlayedMatch(), SquadEditor.Coach(assistant), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void Expired_staff_cannot_record_the_sheet()
    {
        var (squad, _) = TestData.NewSquad();
        var assistant = Guid.NewGuid();
        squad.AddStaff(assistant, Domain.Squads.StaffRole.AssistantCoach, TestData.Now.AddDays(-30), TestData.Today.AddDays(-1), Guid.NewGuid());
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, TestData.PlayedMatch(), SquadEditor.Coach(assistant), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void Cannot_record_on_a_scheduled_match()
    {
        var (squad, coachId) = TestData.NewSquad();
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, TestData.ScheduledMatch(), SquadEditor.Coach(coachId), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void Cannot_record_for_a_match_the_team_does_not_play()
    {
        var (squad, coachId) = TestData.NewSquad(teamId: Guid.NewGuid());
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, TestData.PlayedMatch(), SquadEditor.Coach(coachId), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void Cannot_record_for_a_match_of_another_season()
    {
        var (squad, coachId) = TestData.NewSquad();
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);
        var otherSeason = Match.Schedule(Guid.NewGuid(), 1, TestData.HomeTeamId, TestData.AwayTeamId, TestData.Now.AddDays(-3), null, null);
        otherSeason.RecordResult(1, 1, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, otherSeason, SquadEditor.Coach(coachId), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void Cannot_record_an_entry_of_another_squad()
    {
        var (squad, coachId) = TestData.NewSquad();
        var (otherSquad, _) = TestData.NewSquad(teamId: TestData.AwayTeamId);
        var foreignEntry = otherSquad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, foreignEntry, TestData.PlayedMatch(), SquadEditor.Coach(coachId), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void Invalid_stats_are_rejected()
    {
        var (squad, coachId) = TestData.NewSquad();
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);
        var stats = TestData.ValidStats() with { ShotsOnTarget = 5 };

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, TestData.PlayedMatch(), SquadEditor.Coach(coachId), stats, TestData.Now));
    }

    [Fact]
    public void Update_replaces_stats_records_the_author_and_bumps_the_timestamp()
    {
        var (squad, coachId) = TestData.NewSquad();
        var assistant = Guid.NewGuid();
        squad.AddStaff(assistant, Domain.Squads.StaffRole.AssistantCoach, TestData.Now);
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);
        var match = TestData.PlayedMatch();
        var line = PlayerMatchPerformance.Record(squad, entry, match, SquadEditor.Coach(coachId), TestData.ValidStats(), TestData.Now);

        line.Update(TestData.ValidStats(goals: 2, assists: 1), entry, match, SquadEditor.Coach(assistant), TestData.Now.AddHours(1));

        Assert.Equal(2, line.Goals);
        Assert.Equal(1, line.Assists);
        Assert.Equal(9.6, line.Rating);
        Assert.Equal(assistant, line.RecordedByCoachId);
        Assert.Equal(TestData.Now, line.LoggedAt);
        Assert.Equal(TestData.Now.AddHours(1), line.UpdatedAt);
    }

    [Fact]
    public void The_club_of_the_team_no_longer_records_the_sheet_only_its_current_staff_does()
    {
        // Desde el 30-11-2026 el club consulta la plantilla, pero el acta la lleva su cuerpo técnico.
        var squad = Squad.Open(TestData.HomeTeamId, TestData.SeasonId, TestData.Now);
        var club = Clubs.Club.Register(Guid.NewGuid(), "CD Vallobín", TestData.Now);
        club.AddTeam(TestData.HomeTeamId, TestData.Now);
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);
        var match = TestData.PlayedMatch();

        var refused = Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, match, SquadEditor.Club(club), TestData.ValidStats(), TestData.Now));
        Assert.Equal(ErrorCode.SheetStaffOnly, refused.Code);
        Assert.False(SquadEditor.Club(club).CanEdit(squad, TestData.Today));

        var coachId = Guid.NewGuid();
        squad.AddStaff(coachId, StaffRole.HeadCoach, TestData.Now);
        var line = PlayerMatchPerformance.Record(squad, entry, match, SquadEditor.Coach(coachId), TestData.ValidStats(), TestData.Now);

        Assert.Equal(coachId, line.RecordedByCoachId);
        Assert.Null(line.RecordedByClubId);
        Assert.True(SquadEditor.Coach(coachId).CanEdit(squad, TestData.Today));
        Assert.False(SquadEditor.Club(club).CanEdit(squad, TestData.Today));
    }

    [Fact]
    public void A_club_cannot_record_the_sheet_of_a_team_it_does_not_manage()
    {
        var (squad, _) = TestData.NewSquad();
        var club = Clubs.Club.Register(Guid.NewGuid(), "Real Titánico", TestData.Now);
        club.AddTeam(TestData.AwayTeamId, TestData.Now);
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);

        Assert.Throws<DomainException>(() =>
            PlayerMatchPerformance.Record(squad, entry, TestData.PlayedMatch(), SquadEditor.Club(club), TestData.ValidStats(), TestData.Now));
    }

    [Fact]
    public void A_match_is_over_once_played_and_its_kickoff_has_passed()
    {
        Assert.True(TestData.PlayedMatch().IsOver(TestData.Now));
        Assert.False(TestData.ScheduledMatch().IsOver(TestData.Now));
        Assert.False(TestData.PlayedMatch().IsOver(TestData.Now.AddDays(-4)));
    }

    [Fact]
    public void ToStats_round_trips_the_recorded_values()
    {
        var (squad, coachId) = TestData.NewSquad();
        var entry = squad.AddPlayer("Pelayo", Position.Forward, 9, null, TestData.Now);
        var stats = TestData.ValidStats(minutes: 75, goals: 0, assists: 2) with { Notes = "  Gran partido  " };

        var line = PlayerMatchPerformance.Record(squad, entry, TestData.PlayedMatch(), SquadEditor.Coach(coachId), stats, TestData.Now);

        Assert.Equal(stats with { Notes = "Gran partido" }, line.ToStats());
    }
}
