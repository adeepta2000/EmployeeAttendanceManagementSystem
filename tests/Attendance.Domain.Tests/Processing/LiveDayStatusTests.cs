using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using FluentAssertions;

namespace Attendance.Domain.Tests.Processing;

/// <summary>
/// The dashboards' live "today" (spec §4.4): a 09:00–18:00 shift with 10 minutes' grace on Monday 2 November 2026,
/// unless a test says otherwise.
/// </summary>
public sealed class LiveDayStatusTests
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
        PunchWindowAfterMinutes: 240);

    private static DateTime At(int hour, int minute) => Monday.ToDateTime(new TimeOnly(hour, minute));

    private static LiveDay Classify(
        DateTime now,
        DayType dayType = DayType.Working,
        ShiftTerms? shift = null,
        LeaveDayPortion? leave = null,
        params (DateTime, PunchType)[] punches)
    {
        shift ??= DayShift;
        return LiveDayStatus.Classify(dayType, shift, PunchWindow.For(Monday, shift), punches, leave, Monday, now);
    }

    [Fact]
    public void Before_the_start_plus_grace_nobody_is_absent_yet() =>
        Classify(At(9, 10)).Should().Be(new LiveDay(LiveDayState.NotYetIn, false), "10 minutes late with 10 grace isn't late (BR-03)");

    [Fact]
    public void After_the_start_plus_grace_without_a_punch_is_absent() =>
        Classify(At(9, 11)).Should().Be(new LiveDay(LiveDayState.Absent, false));

    [Theory]
    [InlineData(8, 55, false)]
    [InlineData(9, 10, false)]
    [InlineData(9, 11, true)]
    public void A_punch_makes_the_employee_present_and_late_after_the_grace(int hour, int minute, bool late) =>
        Classify(At(12, 0), punches: [(At(hour, minute), PunchType.In)]).Should().Be(new LiveDay(LiveDayState.Present, late));

    [Fact]
    public void Punches_outside_the_window_or_after_now_dont_count()
    {
        Classify(At(9, 30), punches: [(At(6, 30), PunchType.In)]).State.Should().Be(LiveDayState.Absent, "06:30 is before the 07:00 window");
        Classify(At(9, 30), punches: [(At(9, 45), PunchType.In)]).State.Should().Be(LiveDayState.Absent, "a punch after now is a clock error");
    }

    [Fact]
    public void The_first_in_punch_decides_lateness_not_a_stray_out_before_it() =>
        Classify(At(12, 0), punches: [(At(8, 0), PunchType.Out), (At(9, 40), PunchType.In)])
            .Should().Be(new LiveDay(LiveDayState.Present, true));

    [Fact]
    public void Full_day_leave_wins_over_punches_BR_11() =>
        Classify(At(12, 0), leave: LeaveDayPortion.Full, punches: [(At(9, 0), PunchType.In)])
            .Should().Be(new LiveDay(LiveDayState.OnLeave, false));

    [Fact]
    public void With_first_half_leave_the_expected_start_is_mid_shift()
    {
        // 09:00–18:00 is 540 minutes; half of it is 13:30.
        Classify(At(13, 35), leave: LeaveDayPortion.FirstHalf).State.Should().Be(LiveDayState.NotYetIn);
        Classify(At(13, 41), leave: LeaveDayPortion.FirstHalf).State.Should().Be(LiveDayState.Absent);
        Classify(At(14, 0), leave: LeaveDayPortion.FirstHalf, punches: [(At(13, 30), PunchType.In)])
            .Should().Be(new LiveDay(LiveDayState.Present, false));
    }

    [Theory]
    [InlineData(DayType.WeeklyOff)]
    [InlineData(DayType.Holiday)]
    public void A_day_off_is_off_unless_the_employee_came_and_then_never_late(DayType dayType)
    {
        Classify(At(12, 0), dayType).Should().Be(new LiveDay(LiveDayState.Off, false));
        Classify(At(12, 0), dayType, punches: [(At(11, 0), PunchType.In)]).Should().Be(new LiveDay(LiveDayState.Present, false));
    }

    [Fact]
    public void Without_a_shift_nobody_is_late_or_absent_before_processing()
    {
        var window = PunchWindow.For(Monday, shift: null);

        LiveDayStatus.Classify(DayType.Working, null, window, [], null, Monday, At(23, 0))
            .Should().Be(new LiveDay(LiveDayState.NotYetIn, false));
        LiveDayStatus.Classify(DayType.Working, null, window, [(At(11, 0), PunchType.In)], null, Monday, At(23, 0))
            .Should().Be(new LiveDay(LiveDayState.Present, false));
    }

    [Fact]
    public void A_night_shift_is_expected_from_its_start_on_the_shift_date_BR_12()
    {
        var night = DayShift with { StartTime = new TimeOnly(22, 0), EndTime = new TimeOnly(6, 0) };

        Classify(At(21, 0), shift: night).State.Should().Be(LiveDayState.NotYetIn);
        Classify(At(22, 15), shift: night).State.Should().Be(LiveDayState.Absent);
        Classify(At(23, 0), shift: night, punches: [(At(21, 55), PunchType.In)]).Should().Be(new LiveDay(LiveDayState.Present, false));
    }
}
