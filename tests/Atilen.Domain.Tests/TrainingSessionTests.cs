using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Trainings;

namespace Atilen.Domain.Tests;

public class TrainingSessionTests
{
    private static readonly DateTimeOffset Tomorrow = TestData.Now.AddDays(1);

    private static (Squad Squad, SquadEditor Editor, SquadPlayer Pelayo, SquadPlayer Nel) SquadWithTwoPlayers()
    {
        var (squad, coachId) = TestData.NewSquad();
        var pelayo = squad.AddPlayer("Pelayo Fernández", Position.Forward, 9, null, TestData.Now);
        var nel = squad.AddPlayer("Nel Suárez", Position.Goalkeeper, 1, null, TestData.Now);
        return (squad, SquadEditor.Coach(coachId), pelayo, nel);
    }

    private static TrainingSession Plan(Squad squad, SquadEditor editor, TrainingKind kind = TrainingKind.Season, string? title = null, int minutes = 90) =>
        TrainingSession.Plan(squad, editor, kind, title, Tomorrow, minutes, "Campo de La Florida", null, TestData.Now);

    [Fact]
    public void Plan_counts_on_every_active_player_and_titles_the_session_by_its_kind()
    {
        var (squad, editor, pelayo, nel) = SquadWithTwoPlayers();
        squad.RemovePlayer(nel.Id, TestData.Now);

        var session = Plan(squad, editor, TrainingKind.Preseason);

        Assert.Equal("Pretemporada", session.Title);
        Assert.Equal(Tomorrow.AddMinutes(90), session.EndsAt);
        Assert.Equal(editor.CoachId, session.CreatedByCoachId);
        var line = Assert.Single(session.Attendance);
        Assert.Equal((pelayo.Id, AttendanceStatus.Expected), (line.SquadPlayerId, line.Status));
        Assert.False(session.HasStarted(TestData.Now));
        Assert.True(session.HasStarted(Tomorrow));
    }

    [Fact]
    public void Duration_and_kind_are_checked()
    {
        var (squad, editor, _, _) = SquadWithTwoPlayers();

        var tooShort = Assert.Throws<DomainException>(() => Plan(squad, editor, minutes: TrainingCatalog.MinDurationMinutes - 1));
        var tooLong = Assert.Throws<DomainException>(() => Plan(squad, editor, minutes: TrainingCatalog.MaxDurationMinutes + 1));
        var badKind = Assert.Throws<DomainException>(() => Plan(squad, editor, (TrainingKind)42));

        Assert.Equal(ErrorCode.TrainingDurationRange, tooShort.Code);
        Assert.Equal(ErrorCode.TrainingDurationRange, tooLong.Code);
        Assert.Equal(ErrorCode.TrainingInvalidKind, badKind.Code);
    }

    [Fact]
    public void A_weekly_series_takes_the_chosen_weekdays_until_the_limit_keeping_the_time()
    {
        // El lunes 19 de octubre de 2026 a las 19:30.
        var first = new DateTimeOffset(2026, 10, 19, 19, 30, 0, TimeSpan.Zero);

        var dates = TrainingSession.SeriesDates(first, new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Wednesday }, new DateOnly(2026, 10, 30), TimeZoneInfo.Utc);

        Assert.Equal([19, 21, 26, 28], dates.Select(d => d.Day));
        Assert.All(dates, d => Assert.Equal(new TimeSpan(19, 30, 0), d.TimeOfDay));
    }

    [Fact]
    public void A_series_needs_weekdays_and_has_a_ceiling()
    {
        var first = new DateTimeOffset(2026, 10, 19, 19, 30, 0, TimeSpan.Zero);
        var everyDay = Enum.GetValues<DayOfWeek>().ToHashSet();

        var none = Assert.Throws<DomainException>(() => TrainingSession.SeriesDates(first, new HashSet<DayOfWeek>(), new DateOnly(2026, 10, 30), TimeZoneInfo.Utc));
        var tooMany = Assert.Throws<DomainException>(() => TrainingSession.SeriesDates(first, everyDay, new DateOnly(2026, 10, 19).AddDays(TrainingCatalog.MaxSeriesSessions), TimeZoneInfo.Utc));

        Assert.Equal(ErrorCode.TrainingRepeatWeekdays, none.Code);
        Assert.Equal(ErrorCode.TrainingRepeatRange, tooMany.Code);
        Assert.Equal(TrainingCatalog.MaxSeriesSessions, TrainingSession.SeriesDates(first, everyDay, new DateOnly(2026, 10, 19).AddDays(TrainingCatalog.MaxSeriesSessions - 1), TimeZoneInfo.Utc).Count);
    }

    [Fact]
    public void Items_keep_their_order_and_add_up_the_planned_minutes()
    {
        var (squad, editor, _, _) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);
        var libraryId = Guid.NewGuid();

        session.ReplaceItems(
        [
            new(libraryId, "Rondo", ExerciseType.Technical, 20, null),
            new(null, "Calentamiento", ExerciseType.Warmup, 15, "Con balón"),
        ], TestData.Now);

        Assert.Equal(["Rondo", "Calentamiento"], session.Items.OrderBy(i => i.Order).Select(i => i.Name));
        Assert.Equal(libraryId, session.Items.First().ExerciseId);
        Assert.Equal(35, session.PlannedMinutes);

        session.ReplaceItems([new(null, "Partidillo", ExerciseType.Game, 30, null)], TestData.Now);
        Assert.Equal(30, session.PlannedMinutes);

        var drafts = Enumerable.Range(0, TrainingCatalog.MaxItems + 1).Select(i => new TrainingItemDraft(null, $"Ejercicio {i}", ExerciseType.Other, 5, null)).ToList();
        Assert.Equal(ErrorCode.TrainingItemsTooMany, Assert.Throws<DomainException>(() => session.ReplaceItems(drafts, TestData.Now)).Code);
    }

    [Fact]
    public void With_exercises_the_session_lasts_what_they_add_up_and_each_one_says_who_does_it()
    {
        var (squad, editor, _, _) = SquadWithTwoPlayers();
        var session = Plan(squad, editor, minutes: 80);

        session.ReplaceItems(
        [
            new(null, "Posesiones", ExerciseType.Warmup, 30, null),
            new(null, "Blocajes", ExerciseType.Technical, 20, null, TrainingGroup.Goalkeepers),
            new(null, "Centros y remates", ExerciseType.Technical, 60, null, TrainingGroup.Defenders | TrainingGroup.Forwards),
            new(null, "Partidillo", ExerciseType.Game, 10, null, TrainingGroup.All),
        ], TestData.Now);

        Assert.Equal(120, session.DurationMinutes);
        Assert.Equal(Tomorrow.AddMinutes(120), session.EndsAt);
        Assert.Equal(
            [TrainingGroup.None, TrainingGroup.Goalkeepers, TrainingGroup.Defenders | TrainingGroup.Forwards, TrainingGroup.None],
            session.Items.OrderBy(i => i.Order).Select(i => i.Groups));
        Assert.Equal([Position.Defender, Position.Forward], TrainingGroups.Positions(session.Items.Single(i => i.Name == "Centros y remates").Groups));
        Assert.Equal(TrainingGroup.None, TrainingGroups.From([Position.Goalkeeper, Position.Defender, Position.Midfielder, Position.Forward]));

        session.Update(TrainingKind.Season, null, Tomorrow, 45, null, null, TestData.Now);
        Assert.Equal(120, session.DurationMinutes);

        var tooShort = Assert.Throws<DomainException>(() => session.ReplaceItems([new(null, "Charla", ExerciseType.Other, 10, null)], TestData.Now));
        Assert.Equal(ErrorCode.TrainingDurationRange, tooShort.Code);
        Assert.Equal(4, session.Items.Count);
    }

    [Fact]
    public void An_item_needs_a_known_type_and_a_sensible_duration()
    {
        var (squad, editor, _, _) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);

        var badType = Assert.Throws<DomainException>(() => session.ReplaceItems([new(null, "Raro", (ExerciseType)77, 10, null)], TestData.Now));
        var badDuration = Assert.Throws<DomainException>(() => session.ReplaceItems([new(null, "Eterno", ExerciseType.Physical, 0, null)], TestData.Now));

        Assert.Equal(ErrorCode.ExerciseInvalidType, badType.Code);
        Assert.Equal(ErrorCode.ExerciseDurationRange, badDuration.Code);
    }

    [Fact]
    public void The_staff_marks_who_missed_and_the_reason_only_stays_for_absences()
    {
        var (squad, editor, pelayo, nel) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);

        var missed = session.SetAttendance(pelayo.Id, AttendanceStatus.Missed, "Sin avisar", TestData.Now);
        var attended = session.SetAttendance(nel.Id, AttendanceStatus.Attended, "no importa", TestData.Now);

        Assert.Equal((AttendanceStatus.Missed, "Sin avisar"), (missed.Status, missed.Reason));
        Assert.Equal((AttendanceStatus.Attended, (string?)null), (attended.Status, attended.Reason));
        Assert.Equal(ErrorCode.SquadPlayerNotMember, Assert.Throws<DomainException>(() => session.SetAttendance(Guid.NewGuid(), AttendanceStatus.Attended, null, TestData.Now)).Code);
        Assert.Equal(ErrorCode.TrainingAttendanceInvalid, Assert.Throws<DomainException>(() => session.SetAttendance(pelayo.Id, (AttendanceStatus)9, null, TestData.Now)).Code);
    }

    [Fact]
    public void A_player_reports_an_absence_only_before_the_session_starts()
    {
        var (squad, editor, pelayo, _) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);

        var line = session.ReportOwnAbsence(pelayo.Id, true, "Trabajo", TestData.Now);
        Assert.Equal((AttendanceStatus.WillMiss, "Trabajo"), (line.Status, line.Reason));

        line = session.ReportOwnAbsence(pelayo.Id, false, null, TestData.Now);
        Assert.Equal((AttendanceStatus.Expected, (string?)null), (line.Status, line.Reason));

        var late = Assert.Throws<DomainException>(() => session.ReportOwnAbsence(pelayo.Id, true, null, Tomorrow.AddMinutes(5)));
        Assert.Equal(ErrorCode.TrainingAbsencePast, late.Code);
    }

    [Fact]
    public void Answering_leaves_when_the_player_answered_and_the_staff_does_not_erase_it()
    {
        var (squad, editor, pelayo, nel) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);
        Assert.Null(session.AttendanceOf(pelayo.Id)!.RespondedAt);

        var going = session.ReportOwnAbsence(pelayo.Id, false, null, TestData.Now);
        Assert.Equal((AttendanceStatus.Expected, (DateTimeOffset?)TestData.Now), (going.Status, going.RespondedAt));

        // Lo que apunta después el cuerpo técnico cambia el estado, no que contestó; y pasar lista no es contestar.
        session.SetAttendance(pelayo.Id, AttendanceStatus.WillMiss, "Avisó en persona", TestData.Now.AddMinutes(10));
        Assert.Equal(TestData.Now, session.AttendanceOf(pelayo.Id)!.RespondedAt);
        Assert.Null(session.SetAttendance(nel.Id, AttendanceStatus.WillMiss, null, TestData.Now).RespondedAt);
    }

    [Fact]
    public void A_player_added_after_planning_is_counted_once()
    {
        var (squad, editor, _, _) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);
        var later = squad.AddPlayer("Xuan Menéndez", Position.Defender, 4, null, TestData.Now);

        session.EnsureAttendanceFor(squad.ActivePlayers, TestData.Now);
        session.EnsureAttendanceFor(squad.ActivePlayers, TestData.Now);

        Assert.Equal(3, session.Attendance.Count);
        Assert.Equal(AttendanceStatus.Expected, session.AttendanceOf(later.Id)!.Status);
    }

    [Fact]
    public void A_trial_player_gets_his_own_line_once_and_leaves_with_it()
    {
        var (squad, editor, _, _) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);
        var trial = TrialPlayer.Create(squad, editor, "Iyán Cuervo", null, TestData.Now);

        var line = session.AddTrialPlayer(trial, TestData.Now);
        var again = session.AddTrialPlayer(trial, TestData.Now.AddMinutes(1));

        Assert.Same(line, again);
        Assert.Equal(3, session.Attendance.Count);
        Assert.Equal((trial.Id, (Guid?)null, true, AttendanceStatus.Expected), (line.TrialPlayerId, line.SquadPlayerId, line.IsTrial, line.Status));
        Assert.Equal(AttendanceStatus.Attended, session.SetTrialAttendance(trial.Id, AttendanceStatus.Attended, null, TestData.Now).Status);

        session.RemoveTrialPlayer(trial.Id, TestData.Now);
        Assert.Equal(2, session.Attendance.Count);
        Assert.Equal(ErrorCode.TrialPlayerNotInSession, Assert.Throws<DomainException>(() => session.RemoveTrialPlayer(trial.Id, TestData.Now)).Code);
        Assert.Equal(ErrorCode.TrialPlayerNotInSession, Assert.Throws<DomainException>(() => session.SetTrialAttendance(trial.Id, AttendanceStatus.Missed, null, TestData.Now)).Code);
    }

    [Fact]
    public void A_trial_player_of_another_squad_or_already_with_a_card_cannot_join()
    {
        var (squad, editor, _, _) = SquadWithTwoPlayers();
        var (other, _) = TestData.NewSquad(Guid.NewGuid());
        var session = Plan(squad, editor);
        var stranger = TrialPlayer.Create(other, editor, "Iyán Cuervo", null, TestData.Now);
        var promoted = TrialPlayer.Create(squad, editor, "Xuan Menéndez", null, TestData.Now);
        promoted.Promote(squad, Position.Defender, 4, TestData.Now);

        Assert.Equal(ErrorCode.TrialPlayerNotFound, Assert.Throws<DomainException>(() => session.AddTrialPlayer(stranger, TestData.Now)).Code);
        Assert.Equal(ErrorCode.TrialPlayerPromoted, Assert.Throws<DomainException>(() => session.AddTrialPlayer(promoted, TestData.Now)).Code);
    }

    [Fact]
    public void Promoting_moves_the_trial_line_to_the_new_card_or_drops_it_if_the_card_already_has_one()
    {
        var (squad, editor, pelayo, _) = SquadWithTwoPlayers();
        var session = Plan(squad, editor);
        var trial = TrialPlayer.Create(squad, editor, "Iyán Cuervo", "Del Llanera", TestData.Now);
        session.AddTrialPlayer(trial, TestData.Now);
        session.SetTrialAttendance(trial.Id, AttendanceStatus.Attended, null, TestData.Now);

        var card = trial.Promote(squad, Position.Midfielder, 14, TestData.Now.AddDays(1));
        session.PromoteTrialPlayer(trial.Id, card.Id, TestData.Now.AddDays(1));

        Assert.True(trial.IsPromoted);
        Assert.Equal((card.Id, TestData.Now.AddDays(1)), (trial.PromotedSquadPlayerId, trial.PromotedAt));
        Assert.Equal("Iyán Cuervo", card.FullName);
        Assert.Contains(card, squad.ActivePlayers);
        var moved = session.AttendanceOf(card.Id);
        Assert.NotNull(moved);
        Assert.Equal((AttendanceStatus.Attended, false), (moved.Status, moved.IsTrial));
        Assert.Null(session.TrialAttendanceOf(trial.Id));
        Assert.Equal(ErrorCode.TrialPlayerPromoted, Assert.Throws<DomainException>(() => trial.Promote(squad, Position.Midfielder, null, TestData.Now)).Code);
        Assert.Equal(ErrorCode.TrialPlayerPromoted, Assert.Throws<DomainException>(() => trial.Update("Otro", null, TestData.Now)).Code);

        // Si la ficha ya tenía línea (Pelayo), la de prueba sobra.
        var second = TrialPlayer.Create(squad, editor, "Pelayo bis", null, TestData.Now);
        session.AddTrialPlayer(second, TestData.Now);
        session.PromoteTrialPlayer(second.Id, pelayo.Id, TestData.Now);
        Assert.Null(session.TrialAttendanceOf(second.Id));
        Assert.Equal(3, session.Attendance.Count);
    }
}
