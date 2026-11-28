using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using FluentAssertions;

namespace Attendance.Domain.Tests.Processing;

/// <summary>
/// The processing engine's calculation (spec §2.7), against BR-01 to BR-07 and BR-10 to BR-12. Every test
/// uses a 09:00–18:00 day shift (60-minute break, 10-minute grace either side, 240-minute half-day threshold,
/// punch window 2 hours before to 4 hours after) on Monday 2 November 2026, unless it says otherwise.
/// </summary>
public sealed class AttendanceCalculatorTests
{
    private static readonly DateOnly Monday = new(2026, 11, 2);
    private static readonly DateOnly Tuesday = new(2026, 11, 3);

    private static readonly ShiftTerms DayShift = new(
        StartTime: new TimeOnly(9, 0),
        EndTime: new TimeOnly(18, 0),
        BreakMinutes: 60,
        GraceInMinutes: 10,
        GraceOutMinutes: 10,
        HalfDayThresholdMinutes: 240,
        FullDayMinutes: 480,
        PunchWindowBeforeMinutes: 120,
        PunchWindowAfterMinutes: 240);

    private static readonly ShiftTerms NightShift = DayShift with
    {
        StartTime = new TimeOnly(22, 0),
        EndTime = new TimeOnly(6, 0),
    };

    /// <summary>The day shift with a punch window to midnight, for long OT days.</summary>
    private static readonly ShiftTerms LongWindow = DayShift with { PunchWindowAfterMinutes = 360 };

    private static readonly OvertimeTerms WorkingDayOt = new(1.5m, MinimumMinutes: 30, RoundingMinutes: 15, DailyCapMinutes: 240);
    private static readonly OvertimeTerms WeeklyOffOt = WorkingDayOt with { Multiplier = 2.0m };
    private static readonly OvertimeTerms HolidayOt = WorkingDayOt with { Multiplier = 2.5m };

    // ---- A normal day -----------------------------------------------------------------------------------

    [Fact]
    public void A_normal_day_is_present_with_worked_minutes_less_the_break()
    {
        var result = Calculate(Day(In(8, 55), Out(18, 5)));

        result.Status.Should().Be(AttendanceStatus.Present);
        result.FirstInLocal.Should().Be(At(Monday, 8, 55));
        result.LastOutLocal.Should().Be(At(Monday, 18, 5));
        result.WorkedMinutes.Should().Be(550 - 60, "BR-02: (last out − first in) − break");
        result.LateInMinutes.Should().Be(0);
        result.EarlyOutMinutes.Should().Be(0);
        result.OtMinutes.Should().Be(0, "18:05 is before shift end + the 30-minute minimum");
        result.HasAnomaly.Should().BeFalse();
        result.AnomalyNote.Should().BeNull();
        result.IsRegularized.Should().BeFalse();
    }

    // ---- Late-in and grace (BR-03) ----------------------------------------------------------------------

    [Theory]
    [InlineData(6, 0)] // the BR-03 example: 6 minutes late with a 10-minute grace is not late
    [InlineData(9, 0)] // one minute inside the grace
    [InlineData(10, 0)] // exactly at the grace boundary
    [InlineData(11, 11)] // one minute outside: counted in full from the start
    [InlineData(45, 45)]
    public void Late_in_counts_only_after_the_grace_BR03(int minutesLate, int expectedLateIn)
    {
        var result = Calculate(Day(In(9, minutesLate), Out(18, 0)));

        result.LateInMinutes.Should().Be(expectedLateIn);
        result.Status.Should().Be(AttendanceStatus.Present);
    }

    [Fact]
    public void Seconds_never_count_so_ten_minutes_and_59_seconds_late_is_still_inside_the_grace()
    {
        var result = Calculate(Day(new RawPunch(At(Monday, 9, 10).AddSeconds(59), PunchType.In), Out(18, 0)));

        result.LateInMinutes.Should().Be(0);
        result.FirstInLocal.Should().Be(At(Monday, 9, 10));
    }

    [Fact]
    public void Arriving_early_is_never_late()
    {
        Calculate(Day(In(7, 30), Out(18, 0))).LateInMinutes.Should().Be(0);
    }

    // ---- Early-out --------------------------------------------------------------------------------------

    [Fact]
    public void Leaving_early_without_a_grace_counts_every_minute()
    {
        var noGrace = DayShift with { GraceOutMinutes = 0 };

        var result = Calculate(Day(In(9, 0), Out(17, 55)) with { Shift = noGrace });

        result.EarlyOutMinutes.Should().Be(5);
    }

    [Theory]
    [InlineData(9, 0)] // one minute inside the grace
    [InlineData(10, 0)] // exactly at the grace boundary
    [InlineData(11, 11)] // one minute outside: counted in full from the end
    public void Early_out_counts_only_after_the_grace(int minutesEarly, int expectedEarlyOut)
    {
        var result = Calculate(Day(In(9, 0), new RawPunch(At(Monday, 18, 0).AddMinutes(-minutesEarly), PunchType.Out)));

        result.EarlyOutMinutes.Should().Be(expectedEarlyOut);
    }

    // ---- Missing punches are anomalies, not crashes -----------------------------------------------------

    [Fact]
    public void A_missing_out_punch_is_flagged_as_an_anomaly_and_the_day_is_still_present()
    {
        var result = Calculate(Day(In(9, 2)));

        result.Status.Should().Be(AttendanceStatus.Present, "the employee came: BR-01 makes a day absent only with no punch");
        result.HasAnomaly.Should().BeTrue();
        result.AnomalyNote.Should().Contain("09:02").And.Contain("no out punch");
        result.FirstInLocal.Should().Be(At(Monday, 9, 2));
        result.LastOutLocal.Should().BeNull();
        result.WorkedMinutes.Should().Be(0, "an unpaired in has no worked time until it is regularized");
        result.EarlyOutMinutes.Should().Be(0);
        result.OtMinutes.Should().Be(0);
    }

    [Fact]
    public void A_missing_in_punch_is_flagged_as_an_anomaly()
    {
        var result = Calculate(Day(Out(18, 0)));

        result.Status.Should().Be(AttendanceStatus.Present);
        result.HasAnomaly.Should().BeTrue();
        result.AnomalyNote.Should().Contain("18:00").And.Contain("no in punch");
        result.FirstInLocal.Should().BeNull();
        result.LastOutLocal.Should().Be(At(Monday, 18, 0));
        result.WorkedMinutes.Should().Be(0);
    }

    [Fact]
    public void A_missing_out_after_a_complete_pair_counts_only_the_pair_and_is_flagged()
    {
        var result = Calculate(Day(In(9, 0), Out(13, 0), In(14, 0)));

        result.WorkedMinutes.Should().Be(240 - 60);
        result.LastOutLocal.Should().Be(At(Monday, 13, 0));
        result.HasAnomaly.Should().BeTrue();
        result.AnomalyNote.Should().Contain("14:00");
        result.Status.Should().Be(AttendanceStatus.HalfDay, "180 worked minutes is below the 240-minute threshold");
    }

    // ---- Multiple in/out pairs (BR-02) ------------------------------------------------------------------

    [Fact]
    public void Multiple_pairs_sum_their_intervals_and_time_out_between_them_counts_towards_the_break()
    {
        var result = Calculate(Day(In(9, 0), Out(13, 0), In(14, 0), Out(18, 0)));

        result.WorkedMinutes.Should().Be(480, "4h + 4h, and the hour out already covers the 60-minute break");
        result.FirstInLocal.Should().Be(At(Monday, 9, 0));
        result.LastOutLocal.Should().Be(At(Monday, 18, 0));
        result.HasAnomaly.Should().BeFalse();
    }

    [Fact]
    public void A_short_time_out_leaves_the_rest_of_the_break_to_deduct()
    {
        var result = Calculate(Day(In(9, 0), Out(13, 0), In(13, 30), Out(18, 0)));

        result.WorkedMinutes.Should().Be(240 + 270 - 30);
    }

    [Fact]
    public void Punches_of_unknown_direction_pair_up_by_their_order()
    {
        var result = Calculate(Day(Any(9, 0), Any(13, 0), Any(14, 0), Any(18, 0)));

        result.WorkedMinutes.Should().Be(480);
        result.HasAnomaly.Should().BeFalse();
    }

    // ---- Night shifts (BR-12, FR-4.6) -------------------------------------------------------------------

    [Fact]
    public void A_night_shift_from_22_00_Monday_to_06_00_Tuesday_belongs_entirely_to_Monday_BR12()
    {
        var result = Calculate(Day(new RawPunch(At(Monday, 21, 55), PunchType.In), new RawPunch(At(Tuesday, 6, 5), PunchType.Out))
            with { Shift = NightShift });

        result.AttendanceDate.Should().Be(Monday);
        result.Status.Should().Be(AttendanceStatus.Present);
        result.FirstInLocal.Should().Be(At(Monday, 21, 55));
        result.LastOutLocal.Should().Be(At(Tuesday, 6, 5));
        result.WorkedMinutes.Should().Be(490 - 60);
        result.LateInMinutes.Should().Be(0);
        result.EarlyOutMinutes.Should().Be(0);
    }

    [Fact]
    public void A_night_shift_ignores_the_previous_nights_out_punch_on_the_same_calendar_date()
    {
        var punches = new[]
        {
            new RawPunch(At(Monday, 5, 58), PunchType.Out), // Sunday's night shift ending
            new RawPunch(At(Monday, 21, 58), PunchType.In),
            new RawPunch(At(Tuesday, 6, 2), PunchType.Out),
        };

        var result = Calculate(Day(punches) with { Shift = NightShift });

        result.FirstInLocal.Should().Be(At(Monday, 21, 58));
        result.LastOutLocal.Should().Be(At(Tuesday, 6, 2));
        result.HasAnomaly.Should().BeFalse();
    }

    [Fact]
    public void A_night_shift_counts_late_in_and_overtime_across_midnight()
    {
        var result = Calculate(Day(new RawPunch(At(Monday, 22, 15), PunchType.In), new RawPunch(At(Tuesday, 7, 20), PunchType.Out))
            with { Shift = NightShift, Overtime = WorkingDayOt });

        result.LateInMinutes.Should().Be(15);
        result.OtMinutes.Should().Be(45, "OT starts at 06:30 Tuesday; 50 minutes rounds down to 45");
    }

    [Fact]
    public void A_night_shift_is_pending_until_its_punch_window_closes_the_next_morning()
    {
        var input = Day(new RawPunch(At(Monday, 21, 58), PunchType.In)) with { Shift = NightShift };

        Calculate(input with { NowLocal = At(Tuesday, 9, 0) }).Status.Should().Be(AttendanceStatus.Pending);

        var closed = Calculate(input with { NowLocal = At(Tuesday, 10, 1) });
        closed.Status.Should().Be(AttendanceStatus.Present);
        closed.HasAnomaly.Should().BeTrue("by now the missing out punch is a real gap");
    }

    [Fact]
    public void Overlapping_punch_windows_of_a_night_shift_and_the_next_day_shift_split_halfway_between_them()
    {
        // Monday's night shift window runs to 10:00 Tuesday; Tuesday's day shift window opens at 07:00.
        var monday = PunchWindow.For(Monday, NightShift, previousDayShift: NightShift, nextDayShift: DayShift);
        var tuesday = PunchWindow.For(Tuesday, DayShift, previousDayShift: NightShift, nextDayShift: DayShift);

        monday.End.Should().Be(At(Tuesday, 7, 30), "halfway between the 06:00 end and the 09:00 start");
        tuesday.Start.Should().Be(monday.End, "every punch belongs to exactly one date");
        monday.Start.Should().Be(At(Monday, 20, 0));
    }

    [Fact]
    public void A_day_without_a_shift_gives_way_to_a_neighbours_night_shift_window()
    {
        var tuesday = PunchWindow.For(Tuesday, shift: null, previousDayShift: NightShift, nextDayShift: null);

        tuesday.Start.Should().Be(At(Tuesday, 10, 1), "Monday's night shift keeps its whole window");
        tuesday.End.Should().Be(At(Tuesday.AddDays(1), 0, 0));
    }

    // ---- Pending ----------------------------------------------------------------------------------------

    [Fact]
    public void A_day_whose_punch_window_has_not_closed_is_pending_without_anomalies()
    {
        var result = Calculate(Day(In(9, 0)) with { NowLocal = At(Monday, 12, 0) });

        result.Status.Should().Be(AttendanceStatus.Pending);
        result.HasAnomaly.Should().BeFalse("the out punch may still come");
        result.FirstInLocal.Should().Be(At(Monday, 9, 0));
    }

    // ---- Half-day threshold (BR-04) ---------------------------------------------------------------------

    [Theory]
    [InlineData(14, 0, 240, AttendanceStatus.Present)] // exactly on the threshold is not below it
    [InlineData(13, 59, 239, AttendanceStatus.HalfDay)] // one minute below
    [InlineData(10, 30, 30, AttendanceStatus.HalfDay)]
    public void Worked_minutes_below_the_half_day_threshold_make_a_half_day_BR04(
        int outHour, int outMinute, int expectedWorked, AttendanceStatus expectedStatus)
    {
        var result = Calculate(Day(In(9, 0), Out(outHour, outMinute)));

        result.WorkedMinutes.Should().Be(expectedWorked);
        result.Status.Should().Be(expectedStatus);
    }

    // ---- Days without punches (BR-01) -------------------------------------------------------------------

    [Fact]
    public void A_working_day_without_a_punch_is_absent_BR01()
    {
        var result = Calculate(Day());

        result.Status.Should().Be(AttendanceStatus.Absent);
        result.WorkedMinutes.Should().Be(0);
        result.FirstInLocal.Should().BeNull();
        result.HasAnomaly.Should().BeFalse();
    }

    [Theory]
    [InlineData(DayType.WeeklyOff, AttendanceStatus.WeeklyOff)]
    [InlineData(DayType.Holiday, AttendanceStatus.Holiday)]
    public void A_weekly_off_or_holiday_without_a_punch_is_not_absent_BR01(DayType dayType, AttendanceStatus expected)
    {
        var result = Calculate(Day() with { DayType = dayType });

        result.Status.Should().Be(expected);
        result.HasAnomaly.Should().BeFalse();
        result.OtMinutes.Should().Be(0);
    }

    [Fact]
    public void An_approved_leave_day_without_a_punch_is_on_leave_not_absent_BR01()
    {
        var result = Calculate(Day() with { Leave = LeaveDayPortion.Full });

        result.Status.Should().Be(AttendanceStatus.OnLeave);
        result.Leave.Should().Be(LeaveDayPortion.Full);
        result.HasAnomaly.Should().BeFalse();
    }

    // ---- Leave (BR-11) ----------------------------------------------------------------------------------

    [Fact]
    public void Punching_on_a_full_day_of_leave_keeps_the_leave_and_flags_the_punches()
    {
        var result = Calculate(Day(In(9, 0), Out(20, 0)) with { Leave = LeaveDayPortion.Full, Overtime = WorkingDayOt });

        result.Status.Should().Be(AttendanceStatus.OnLeave);
        result.HasAnomaly.Should().BeTrue();
        result.AnomalyNote.Should().Contain("full-day leave");
        result.OtMinutes.Should().Be(0);
        result.LateInMinutes.Should().Be(0);
    }

    [Fact]
    public void First_half_leave_plus_afternoon_attendance_is_one_full_paid_day_BR11()
    {
        var result = Calculate(Day(In(13, 30), Out(18, 0)) with { Leave = LeaveDayPortion.FirstHalf });

        result.Status.Should().Be(AttendanceStatus.Present);
        result.LateInMinutes.Should().Be(0, "with first-half leave the employee is expected at mid-shift, 13:30");
        result.Leave.Should().Be(LeaveDayPortion.FirstHalf);
    }

    [Fact]
    public void First_half_leave_counts_late_in_from_mid_shift()
    {
        var result = Calculate(Day(In(13, 45), Out(18, 0)) with { Leave = LeaveDayPortion.FirstHalf });

        result.LateInMinutes.Should().Be(15);
    }

    [Fact]
    public void Second_half_leave_plus_morning_attendance_is_one_full_paid_day_BR11()
    {
        var result = Calculate(Day(In(9, 0), Out(13, 30)) with { Leave = LeaveDayPortion.SecondHalf });

        result.Status.Should().Be(AttendanceStatus.Present);
        result.EarlyOutMinutes.Should().Be(0, "with second-half leave the employee may leave at mid-shift, 13:30");
    }

    [Theory]
    [InlineData(LeaveDayPortion.FirstHalf)]
    [InlineData(LeaveDayPortion.SecondHalf)]
    public void Half_day_leave_without_any_attendance_is_only_half_a_paid_day(LeaveDayPortion portion)
    {
        var result = Calculate(Day() with { Leave = portion });

        result.Status.Should().Be(AttendanceStatus.HalfDay);
    }

    // ---- Overtime on a working day (BR-05) --------------------------------------------------------------

    [Theory]
    [InlineData(18, 29, 0, 0)] // still inside shift end + 30-minute minimum
    [InlineData(18, 30, 0, 0)] // OT starts now
    [InlineData(18, 44, 0, 0)] // 14 minutes rounds down to 0
    [InlineData(18, 45, 15, 23)] // 22.5 equivalent minutes round half up
    [InlineData(19, 14, 30, 45)] // 44 minutes rounds down to the nearest 15
    [InlineData(19, 30, 60, 90)]
    public void Working_day_OT_begins_after_shift_end_plus_the_minimum_and_rounds_down_BR05(
        int outHour, int outMinute, int expectedOt, int expectedEquivalent)
    {
        var result = Calculate(Day(In(9, 0), Out(outHour, outMinute)) with { Overtime = WorkingDayOt });

        result.OtMinutes.Should().Be(expectedOt);
        result.OtMultiplier.Should().Be(1.5m);
        result.OtEquivalentMinutes.Should().Be(expectedEquivalent);
    }

    [Theory]
    [InlineData(19, 7, 30)] // 37 minutes past 18:30 rounds to 30
    [InlineData(19, 8, 45)] // 38 rounds to 45: a half step rounds up
    public void Nearest_rounding_rounds_to_the_closest_step(int outHour, int outMinute, int expectedOt)
    {
        var rule = WorkingDayOt with { RoundingMode = OvertimeRoundingMode.Nearest };

        Calculate(Day(In(9, 0), Out(outHour, outMinute)) with { Overtime = rule }).OtMinutes.Should().Be(expectedOt);
    }

    [Fact]
    public void Arriving_early_never_creates_overtime_BR05()
    {
        var result = Calculate(Day(In(7, 0), Out(18, 0)) with { Overtime = WorkingDayOt });

        result.OtMinutes.Should().Be(0);
        result.WorkedMinutes.Should().Be(660 - 60, "the early hours are worked time, just not OT");
    }

    [Fact]
    public void Without_an_OT_rule_no_overtime_is_calculated()
    {
        var result = Calculate(Day(In(9, 0), Out(21, 0)));

        result.OtMinutes.Should().Be(0);
        result.OtMultiplier.Should().Be(0m);
    }

    // ---- Overtime on weekly offs and holidays (BR-06) ---------------------------------------------------

    [Fact]
    public void On_a_weekly_off_all_worked_minutes_are_OT_at_the_weekly_off_multiplier_BR06()
    {
        var result = Calculate(Day(In(9, 0), Out(14, 0)) with { DayType = DayType.WeeklyOff, Overtime = WeeklyOffOt });

        result.Status.Should().Be(AttendanceStatus.WeeklyOff);
        result.WorkedMinutes.Should().Be(240);
        result.OtMinutes.Should().Be(240);
        result.OtMultiplier.Should().Be(2.0m);
        result.OtEquivalentMinutes.Should().Be(480);
        result.LateInMinutes.Should().Be(0, "nobody is late on a day off");
    }

    [Fact]
    public void On_a_holiday_all_worked_minutes_are_OT_at_the_holiday_multiplier_BR06()
    {
        var result = Calculate(Day(In(9, 0), Out(14, 7)) with { DayType = DayType.Holiday, Overtime = HolidayOt });

        result.Status.Should().Be(AttendanceStatus.Holiday);
        result.WorkedMinutes.Should().Be(247);
        result.OtMinutes.Should().Be(240, "247 rounds down to the nearest 15");
        result.OtMultiplier.Should().Be(2.5m);
        result.OtEquivalentMinutes.Should().Be(600);
    }

    [Fact]
    public void Work_on_a_day_off_below_the_rules_minimum_earns_no_OT()
    {
        var result = Calculate(Day(In(9, 0), Out(10, 25)) with { DayType = DayType.WeeklyOff, Overtime = WeeklyOffOt });

        result.WorkedMinutes.Should().Be(25);
        result.OtMinutes.Should().Be(0);
    }

    // ---- Daily cap (BR-07) ------------------------------------------------------------------------------

    [Fact]
    public void OT_above_the_daily_cap_is_recorded_in_full_and_flagged_BR07()
    {
        var result = Calculate(Day(In(9, 0), Out(23, 0)) with { Shift = LongWindow, Overtime = WorkingDayOt });

        result.OtMinutes.Should().Be(270, "never silently truncated to the 240-minute cap");
        result.OtExceedsDailyCap.Should().BeTrue();
        result.OtEquivalentMinutes.Should().Be(405);
    }

    [Fact]
    public void OT_exactly_at_the_daily_cap_is_not_flagged()
    {
        var result = Calculate(Day(In(9, 0), Out(22, 30)) with { Shift = LongWindow, Overtime = WorkingDayOt });

        result.OtMinutes.Should().Be(240);
        result.OtExceedsDailyCap.Should().BeFalse();
    }

    // ---- Regularizations (BR-10) ------------------------------------------------------------------------

    [Fact]
    public void An_approved_regularization_supplies_a_missing_out_punch()
    {
        var input = Day(In(9, 0)) with { Regularization = new RegularizedTimes(null, At(Monday, 18, 0)) };

        var result = Calculate(input);

        result.Status.Should().Be(AttendanceStatus.Present);
        result.LastOutLocal.Should().Be(At(Monday, 18, 0));
        result.WorkedMinutes.Should().Be(480);
        result.IsRegularized.Should().BeTrue();
        result.HasAnomaly.Should().BeFalse();
        input.Punches.Should().ContainSingle("the raw punches are never changed");
    }

    [Fact]
    public void An_approved_regularization_supplies_a_missing_in_punch()
    {
        var result = Calculate(Day(Out(18, 0)) with { Regularization = new RegularizedTimes(At(Monday, 9, 0), null) });

        result.FirstInLocal.Should().Be(At(Monday, 9, 0));
        result.WorkedMinutes.Should().Be(480);
        result.HasAnomaly.Should().BeFalse();
    }

    [Fact]
    public void A_regularized_in_replaces_a_wrong_raw_in_and_keeps_the_punches_after_it()
    {
        var result = Calculate(Day(In(10, 30), Out(13, 0), In(14, 0), Out(18, 0))
            with { Regularization = new RegularizedTimes(At(Monday, 9, 0), null) });

        result.FirstInLocal.Should().Be(At(Monday, 9, 0));
        result.LateInMinutes.Should().Be(0);
        result.WorkedMinutes.Should().Be(240 + 240, "09:00–13:00 and 14:00–18:00");
    }

    [Fact]
    public void A_regularization_with_both_times_turns_a_day_without_punches_into_a_present_day()
    {
        var result = Calculate(Day() with { Regularization = new RegularizedTimes(At(Monday, 9, 0), At(Monday, 18, 0)) });

        result.Status.Should().Be(AttendanceStatus.Present);
        result.WorkedMinutes.Should().Be(480);
        result.IsRegularized.Should().BeTrue();
    }

    // ---- Out-of-order and duplicate punches --------------------------------------------------------------

    [Fact]
    public void Punches_given_out_of_order_give_the_same_result_as_in_order()
    {
        var ordered = Calculate(Day(In(9, 0), Out(13, 0), In(14, 0), Out(18, 0)));
        var shuffled = Calculate(Day(Out(18, 0), In(14, 0), In(9, 0), Out(13, 0)));

        shuffled.Should().Be(ordered);
        shuffled.WorkedMinutes.Should().Be(480);
    }

    [Fact]
    public void Duplicate_taps_are_discarded()
    {
        var result = Calculate(Day(In(9, 0), In(9, 0), In(9, 1), Out(18, 0), Out(18, 0), Any(18, 1)));

        result.FirstInLocal.Should().Be(At(Monday, 9, 0));
        result.LastOutLocal.Should().Be(At(Monday, 18, 1));
        result.WorkedMinutes.Should().Be(541 - 60);
        result.HasAnomaly.Should().BeFalse();
    }

    [Fact]
    public void A_second_in_while_already_in_is_ignored_and_the_first_in_stands()
    {
        var result = Calculate(Day(In(9, 0), In(9, 40), Out(18, 0)));

        result.FirstInLocal.Should().Be(At(Monday, 9, 0));
        result.WorkedMinutes.Should().Be(480);
        result.HasAnomaly.Should().BeFalse();
    }

    [Fact]
    public void A_second_out_after_a_pair_moves_the_end_so_the_last_out_counts()
    {
        var result = Calculate(Day(In(9, 0), Out(17, 0), Out(18, 0)));

        result.LastOutLocal.Should().Be(At(Monday, 18, 0));
        result.EarlyOutMinutes.Should().Be(0);
        result.WorkedMinutes.Should().Be(480);
    }

    [Fact]
    public void Punches_outside_the_shifts_window_are_ignored()
    {
        // The window is 07:00 to 22:00; the 06:00 punch belongs to no shift of this date.
        var result = Calculate(Day(In(6, 0), In(9, 0), Out(18, 0), Any(22, 30)));

        result.FirstInLocal.Should().Be(At(Monday, 9, 0));
        result.LastOutLocal.Should().Be(At(Monday, 18, 0));
        result.HasAnomaly.Should().BeFalse();
    }

    // ---- No shift ---------------------------------------------------------------------------------------

    [Fact]
    public void A_working_day_without_a_shift_counts_worked_time_but_flags_the_missing_shift()
    {
        var result = Calculate(Day(In(9, 0), Out(18, 0)) with { Shift = null, Overtime = WorkingDayOt });

        result.Status.Should().Be(AttendanceStatus.Present);
        result.WorkedMinutes.Should().Be(540, "no shift, so no break to deduct");
        result.LateInMinutes.Should().Be(0);
        result.OtMinutes.Should().Be(0);
        result.HasAnomaly.Should().BeTrue();
        result.AnomalyNote.Should().Contain("No shift");
    }

    // ---- Purity -----------------------------------------------------------------------------------------

    [Fact]
    public void The_same_input_always_gives_the_same_result()
    {
        var input = Day(In(9, 7), Out(13, 0), In(13, 40), Out(20, 3)) with
        {
            Overtime = WorkingDayOt,
            Regularization = new RegularizedTimes(At(Monday, 9, 0), null),
        };

        var first = Calculate(input);
        var second = Calculate(input);

        second.Should().Be(first);
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    /// <summary>A closed Monday working day on the day shift with these punches; no leave, regularization or OT rule.</summary>
    private static AttendanceInput Day(params RawPunch[] punches) => new()
    {
        AttendanceDate = Monday,
        DayType = DayType.Working,
        Shift = DayShift,
        Punches = punches,
        NowLocal = At(Monday.AddDays(7), 0, 0),
    };

    private static AttendanceResult Calculate(AttendanceInput input) => AttendanceCalculator.Calculate(input);

    private static RawPunch In(int hour, int minute) => new(At(Monday, hour, minute), PunchType.In);

    private static RawPunch Out(int hour, int minute) => new(At(Monday, hour, minute), PunchType.Out);

    private static RawPunch Any(int hour, int minute) => new(At(Monday, hour, minute), PunchType.Unknown);

    private static DateTime At(DateOnly date, int hour, int minute) => date.ToDateTime(new TimeOnly(hour, minute));
}
