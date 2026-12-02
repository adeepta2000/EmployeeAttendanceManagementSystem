using Attendance.Domain.Capture;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using FluentAssertions;

namespace Attendance.Domain.Tests.Overtime;

/// <summary>
/// OT as the processing engine calculates it (FR-5.1 to FR-5.5, BR-05 to BR-07): threshold, rounding, day-type
/// multipliers, the daily cap and the two OT modes. Every test uses a 09:00–18:00 day shift with a punch window to
/// midnight on Monday 2 November 2026, and a working-day rule of 1.5×, 30 minutes' minimum, rounding down to 15
/// minutes and a 240-minute daily cap, unless it says otherwise.
/// </summary>
public sealed class OvertimeCalculationTests
{
    private static readonly DateOnly Monday = new(2026, 11, 2);

    private static readonly ShiftTerms DayShift = new(
        StartTime: new TimeOnly(9, 0),
        EndTime: new TimeOnly(18, 0),
        BreakMinutes: 60,
        GraceInMinutes: 10,
        GraceOutMinutes: 10,
        HalfDayThresholdMinutes: 240,
        FullDayMinutes: 480,
        PunchWindowBeforeMinutes: 120,
        PunchWindowAfterMinutes: 360);

    private static readonly OvertimeTerms Auto = new(1.5m, MinimumMinutes: 30, RoundingMinutes: 15, DailyCapMinutes: 240, MonthlyCapMinutes: 3600);
    private static readonly OvertimeTerms PreApproved = Auto with { RequiresPreApproval = true };

    // ---- Threshold (FR-5.2, BR-05) ----------------------------------------------------------------------

    [Theory]
    [InlineData(18, 0)] // leaving on time
    [InlineData(18, 29)] // a minute short of the threshold
    [InlineData(18, 30)] // exactly on it: OT starts now, so there is none yet
    public void No_OT_until_the_threshold_after_shift_end_is_passed(int outHour, int outMinute)
    {
        var result = Calculate(WorkingDay(Out(outHour, outMinute)));

        result.OtMinutes.Should().Be(0);
        result.PunchedOtMinutes.Should().Be(0);
        OvertimeOutcome.From(result, Rule(DayType.Working, Auto), authorizedMinutes: null)
            .Should().BeNull("a day without OT that counts gets no record");
    }

    [Fact]
    public void Past_the_threshold_only_the_minutes_after_it_count_not_the_threshold_itself()
    {
        // Out at 19:40: 100 minutes after shift end, 70 after the threshold, rounded down to 60.
        Calculate(WorkingDay(Out(19, 40))).OtMinutes.Should().Be(60);
    }

    [Fact]
    public void Arriving_early_never_counts_as_OT_BR05()
    {
        var result = Calculate(WorkingDay(Out(18, 20)) with { Punches = [In(7, 30), Out(18, 20)] });

        result.OtMinutes.Should().Be(0, "OT begins after shift end + threshold, never before the shift");
    }

    [Fact]
    public void Work_on_a_day_off_below_the_threshold_earns_no_OT()
    {
        var result = Calculate(WorkingDay(Out(9, 29)) with
        {
            DayType = DayType.WeeklyOff,
            Shift = DayShift with { BreakMinutes = 0 },
            Overtime = Auto with { Multiplier = 2.0m },
        });

        result.WorkedMinutes.Should().Be(29);
        result.OtMinutes.Should().Be(0);
    }

    // ---- Rounding (FR-5.3) ------------------------------------------------------------------------------

    [Theory]
    [InlineData(18, 44, 14, 0)] // 14 minutes past the threshold: below one step
    [InlineData(18, 45, 15, 15)] // exactly one step
    [InlineData(18, 59, 29, 15)] // a minute short of two steps
    [InlineData(19, 0, 30, 30)]
    [InlineData(19, 14, 44, 30)]
    [InlineData(19, 15, 45, 45)]
    [InlineData(22, 29, 239, 225)]
    [InlineData(22, 30, 240, 240)] // exactly the daily cap
    public void OT_rounds_down_to_the_last_whole_15_minutes(int outHour, int outMinute, int unrounded, int expected)
    {
        var result = Calculate(WorkingDay(Out(outHour, outMinute)));

        result.OtMinutes.Should().Be(expected, $"{unrounded} minutes past the threshold round down to {expected}");
        result.OtEquivalentMinutes.Should().Be((int)Math.Round(expected * 1.5m, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void Seconds_never_push_OT_over_a_rounding_boundary()
    {
        var almost = new RawPunch(At(18, 44).AddSeconds(59), PunchType.Out);

        Calculate(WorkingDay(almost)).OtMinutes.Should().Be(0);
    }

    // ---- Day-type multipliers (FR-5.1, BR-06) -----------------------------------------------------------

    [Fact]
    public void A_weekly_off_counts_every_worked_minute_at_the_weekly_off_multiplier()
    {
        var rule = Auto with { Multiplier = 2.0m };

        var result = Calculate(WorkingDay(Out(15, 10)) with { DayType = DayType.WeeklyOff, Overtime = rule });

        result.WorkedMinutes.Should().Be(370 - 60);
        result.OtMinutes.Should().Be(300, "BR-06: all 310 worked minutes, rounded down to 15");
        result.OtMultiplier.Should().Be(2.0m);
        result.OtEquivalentMinutes.Should().Be(600);
        result.Status.Should().Be(AttendanceStatus.WeeklyOff);
    }

    [Fact]
    public void A_holiday_counts_every_worked_minute_at_the_holiday_multiplier()
    {
        var rule = Auto with { Multiplier = 2.5m };

        var result = Calculate(WorkingDay(Out(13, 0)) with { DayType = DayType.Holiday, Overtime = rule });

        result.OtMinutes.Should().Be(180);
        result.OtMultiplier.Should().Be(2.5m);
        result.OtEquivalentMinutes.Should().Be(450);
        result.Status.Should().Be(AttendanceStatus.Holiday);
    }

    [Fact]
    public void The_record_persists_raw_times_multiplier_as_its_equivalent_minutes()
    {
        var rule = Rule(DayType.Holiday, Auto with { Multiplier = 2.5m });
        var result = Calculate(WorkingDay(Out(11, 30)) with { DayType = DayType.Holiday, Overtime = rule.ToTerms() });

        var outcome = OvertimeOutcome.From(result, rule, authorizedMinutes: null)!;

        outcome.RawOtMinutes.Should().Be(90);
        outcome.EquivalentMinutes.Should().Be(225, "EquivalentMinutes = RawOtMinutes × AppliedMultiplier");
    }

    [Fact]
    public void Equivalent_minutes_round_a_half_minute_up()
    {
        var outcome = new OvertimeOutcome(1, DayType.Working, 15, null, 15, 1.5m, false);

        outcome.EquivalentMinutes.Should().Be(23, "15 × 1.5 = 22.5");
    }

    // ---- Daily cap (BR-07, FR-5.4) ----------------------------------------------------------------------

    [Fact]
    public void A_day_above_the_daily_cap_is_recorded_in_full_and_flagged_never_truncated()
    {
        var rule = Rule(DayType.Working, Auto);
        var result = Calculate(WorkingDay(Out(23, 0)));

        result.OtMinutes.Should().Be(270, "18:30 to 23:00");
        result.OtExceedsDailyCap.Should().BeTrue();

        var record = OvertimeRecord.Create(DailyFor(result), OvertimeOutcome.From(result, rule, null)!);
        record.RawOtMinutes.Should().Be(270, "BR-07: never silently truncated to the 240-minute cap");
        record.EquivalentMinutes.Should().Be(405);
        record.ExceedsDailyCap.Should().BeTrue();
    }

    [Fact]
    public void OT_exactly_at_the_daily_cap_is_not_flagged()
    {
        var result = Calculate(WorkingDay(Out(22, 30)));

        result.OtMinutes.Should().Be(240);
        result.OtExceedsDailyCap.Should().BeFalse();
    }

    [Fact]
    public void Without_a_daily_cap_nothing_is_ever_flagged()
    {
        var result = Calculate(WorkingDay(Out(23, 0)) with { Overtime = Auto with { DailyCapMinutes = null } });

        result.OtMinutes.Should().Be(270);
        result.OtExceedsDailyCap.Should().BeFalse();
    }

    // ---- Pre-approved mode (FR-5.5) ---------------------------------------------------------------------

    [Fact]
    public void Pre_approved_mode_counts_only_the_authorized_minutes_when_more_was_worked()
    {
        // Out at 20:30: 120 minutes of OT on the punches, 60 authorized.
        var result = Calculate(WorkingDay(Out(20, 30)) with { Overtime = PreApproved, AuthorizedOtMinutes = 60 });

        result.PunchedOtMinutes.Should().Be(120);
        result.OtMinutes.Should().Be(60, "only authorized hours count");
        result.OtEquivalentMinutes.Should().Be(90);

        var outcome = OvertimeOutcome.From(result, Rule(DayType.Working, PreApproved), 60)!;
        outcome.PunchedOtMinutes.Should().Be(120);
        outcome.AuthorizedMinutes.Should().Be(60);
        outcome.RawOtMinutes.Should().Be(60);
    }

    [Fact]
    public void Pre_approved_mode_without_any_authorization_produces_zero_OT()
    {
        var result = Calculate(WorkingDay(Out(21, 0)) with { Overtime = PreApproved, AuthorizedOtMinutes = null });

        result.PunchedOtMinutes.Should().Be(150, "the punches still show it");
        result.OtMinutes.Should().Be(0, "nothing was authorized before the day");
        result.OtEquivalentMinutes.Should().Be(0);
        result.OtExceedsDailyCap.Should().BeFalse();
        OvertimeOutcome.From(result, Rule(DayType.Working, PreApproved), null).Should().BeNull("no record: nothing counts");
    }

    [Fact]
    public void Pre_approved_mode_never_counts_more_than_the_punches_show_BR05()
    {
        var result = Calculate(WorkingDay(Out(19, 0)) with { Overtime = PreApproved, AuthorizedOtMinutes = 240 });

        result.OtMinutes.Should().Be(30, "an authorization limits OT; it never adds hours nobody punched");
    }

    [Fact]
    public void Pre_approved_minutes_are_rounded_by_the_rule_too()
    {
        var result = Calculate(WorkingDay(Out(21, 0)) with { Overtime = PreApproved, AuthorizedOtMinutes = 50 });

        result.OtMinutes.Should().Be(45, "50 authorized minutes round down to 45");
    }

    [Fact]
    public void Pre_approved_mode_on_a_weekly_off_limits_the_whole_day_to_the_authorization()
    {
        var rule = PreApproved with { Multiplier = 2.0m };

        var result = Calculate(WorkingDay(Out(15, 0)) with { DayType = DayType.WeeklyOff, Overtime = rule, AuthorizedOtMinutes = 120 });

        result.PunchedOtMinutes.Should().Be(300);
        result.OtMinutes.Should().Be(120);
        result.OtEquivalentMinutes.Should().Be(240);
    }

    [Fact]
    public void Auto_mode_ignores_an_authorization()
    {
        var result = Calculate(WorkingDay(Out(20, 30)) with { AuthorizedOtMinutes = 15 });

        result.OtMinutes.Should().Be(120);
        OvertimeOutcome.From(result, Rule(DayType.Working, Auto), 15)!.AuthorizedMinutes.Should().BeNull();
    }

    [Fact]
    public void The_daily_cap_applies_to_the_authorized_minutes_that_count()
    {
        var result = Calculate(WorkingDay(Out(23, 50)) with { Overtime = PreApproved, AuthorizedOtMinutes = 300 });

        result.OtMinutes.Should().Be(300);
        result.OtExceedsDailyCap.Should().BeTrue("a manager authorizing past the cap is still flagged for HR (BR-07)");
    }

    // ---- Days that get no record ------------------------------------------------------------------------

    [Fact]
    public void A_day_still_open_gets_no_record_yet()
    {
        var result = Calculate(WorkingDay(Out(20, 0)) with { NowLocal = At(20, 30) });

        result.Status.Should().Be(AttendanceStatus.Pending);
        OvertimeOutcome.From(result, Rule(DayType.Working, Auto), null).Should().BeNull();
    }

    [Fact]
    public void A_day_without_a_rule_gets_no_record()
    {
        var result = Calculate(WorkingDay(Out(20, 0)) with { Overtime = null });

        result.OtMinutes.Should().Be(0);
        OvertimeOutcome.From(result, rule: null, null).Should().BeNull();
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    /// <summary>A closed Monday working day: in at 09:00 and out as given, under the auto-calculated rule.</summary>
    private static AttendanceInput WorkingDay(RawPunch lastOut) => new()
    {
        AttendanceDate = Monday,
        DayType = DayType.Working,
        Shift = DayShift,
        Punches = [In(9, 0), lastOut],
        Overtime = Auto,
        NowLocal = Monday.AddDays(7).ToDateTime(TimeOnly.MinValue),
    };

    private static AttendanceResult Calculate(AttendanceInput input) => AttendanceCalculator.Calculate(input);

    internal static OvertimeRule Rule(DayType dayType, OvertimeTerms terms, long id = 1) =>
        OvertimeTestData.WithId(OvertimeRule.Create("Test rule", 10, dayType, terms, new DateOnly(2026, 1, 1), null), id);

    private static AttendanceDaily DailyFor(AttendanceResult result) =>
        AttendanceDaily.Create(7, null, result, DateTime.UtcNow, AttendanceDaily.SystemActor);

    private static RawPunch In(int hour, int minute) => new(At(hour, minute), PunchType.In);

    private static RawPunch Out(int hour, int minute) => new(At(hour, minute), PunchType.Out);

    private static DateTime At(int hour, int minute) => Monday.ToDateTime(new TimeOnly(hour, minute));
}
