using Attendance.Domain.Leave;
using Attendance.Domain.Scheduling;
using FluentAssertions;

namespace Attendance.Domain.Tests.Leave;

/// <summary>
/// Counting the days a leave application takes (FR-6.3, FR-6.4): working days only, half days at either end.
/// December 2026 under a Friday and Saturday weekly off, with Victory Day on Wednesday 16 December: Tuesday 1
/// December, Thursday 3, Friday 4 and Saturday 5 (off), Sunday 6.
/// </summary>
public sealed class LeaveDayCounterTests
{
    private static readonly DateOnly Tue1 = new(2026, 12, 1);
    private static readonly DateOnly Wed2 = new(2026, 12, 2);
    private static readonly DateOnly Thu3 = new(2026, 12, 3);
    private static readonly DateOnly Fri4 = new(2026, 12, 4);
    private static readonly DateOnly Sat5 = new(2026, 12, 5);
    private static readonly DateOnly Sun6 = new(2026, 12, 6);
    private static readonly DateOnly VictoryDay = new(2026, 12, 16);

    [Fact]
    public void A_range_spanning_a_weekend_counts_the_working_days_and_excludes_the_weekly_offs()
    {
        var count = Count(Thu3, Sun6);

        count.Days.Should().Equal(new LeaveDay(Thu3, LeaveDayPortion.Full), new LeaveDay(Sun6, LeaveDayPortion.Full));
        count.TotalDays.Should().Be(2);
        count.Excluded.Should().Equal(
            new ExcludedLeaveDay(Fri4, DayType.WeeklyOff, null),
            new ExcludedLeaveDay(Sat5, DayType.WeeklyOff, null));
    }

    [Fact]
    public void A_range_containing_a_holiday_excludes_it_by_name()
    {
        var count = Count(VictoryDay.AddDays(-1), VictoryDay.AddDays(1));

        count.Days.Select(d => d.Date).Should().Equal(VictoryDay.AddDays(-1), VictoryDay.AddDays(1));
        count.TotalDays.Should().Be(2);
        count.Excluded.Should().ContainSingle().Which.Should().Be(new ExcludedLeaveDay(VictoryDay, DayType.Holiday, "Victory Day"));
    }

    [Fact]
    public void A_half_day_on_the_first_day_only_takes_the_second_half_of_it()
    {
        var count = Count(Tue1, Thu3, halfDayStart: true);

        count.Days.Should().Equal(
            new LeaveDay(Tue1, LeaveDayPortion.SecondHalf),
            new LeaveDay(Wed2, LeaveDayPortion.Full),
            new LeaveDay(Thu3, LeaveDayPortion.Full));
        count.TotalDays.Should().Be(2.5m);
    }

    [Fact]
    public void Half_days_on_both_ends_take_the_second_half_of_the_first_and_the_first_half_of_the_last()
    {
        var count = Count(Tue1, Thu3, halfDayStart: true, halfDayEnd: true);

        count.Days.Should().Equal(
            new LeaveDay(Tue1, LeaveDayPortion.SecondHalf),
            new LeaveDay(Wed2, LeaveDayPortion.Full),
            new LeaveDay(Thu3, LeaveDayPortion.FirstHalf));
        count.TotalDays.Should().Be(2m);
    }

    [Theory]
    [InlineData(true, false, LeaveDayPortion.SecondHalf)]
    [InlineData(false, true, LeaveDayPortion.FirstHalf)]
    public void A_single_day_half_day_application_counts_half_a_day(bool halfDayStart, bool halfDayEnd, LeaveDayPortion portion)
    {
        var count = Count(Tue1, Tue1, halfDayStart, halfDayEnd);

        count.Days.Should().ContainSingle().Which.Should().Be(new LeaveDay(Tue1, portion));
        count.TotalDays.Should().Be(0.5m);
        count.Excluded.Should().BeEmpty();
    }

    [Fact]
    public void A_single_full_day_counts_one()
    {
        Count(Tue1, Tue1).TotalDays.Should().Be(1);
    }

    [Fact]
    public void A_single_day_cant_be_both_halves()
    {
        var act = () => Count(Tue1, Tue1, halfDayStart: true, halfDayEnd: true);

        act.Should().Throw<ArgumentException>().WithMessage("*morning or the afternoon*");
    }

    [Fact]
    public void A_half_day_flag_on_a_weekly_off_changes_nothing_and_is_reported_for_the_policy()
    {
        var count = Count(Fri4, Sun6, halfDayStart: true);

        count.Days.Should().Equal(new LeaveDay(Sun6, LeaveDayPortion.Full));
        count.FirstDayExcluded.Should().BeTrue();
        count.LastDayExcluded.Should().BeFalse();
    }

    [Fact]
    public void A_range_entirely_on_weekly_offs_counts_nothing()
    {
        var count = Count(Fri4, Sat5);

        count.Days.Should().BeEmpty();
        count.TotalDays.Should().Be(0);
        count.Excluded.Should().HaveCount(2);
    }

    [Fact]
    public void Days_are_split_by_calendar_year_for_the_yearly_balances()
    {
        // Wed 30 Dec 2026 to Sun 3 Jan 2027: Fri 1 and Sat 2 Jan are off.
        var count = Count(new DateOnly(2026, 12, 30), new DateOnly(2027, 1, 3), halfDayEnd: true);

        count.TotalDays.Should().Be(2.5m);
        count.DaysByYear.Should().BeEquivalentTo(new Dictionary<int, decimal> { [2026] = 2m, [2027] = 0.5m });
    }

    [Fact]
    public void An_inverted_or_overlong_range_is_refused()
    {
        LeaveDayCounter.FindRangeProblem(Thu3, Tue1, false, false).Should().Contain("on or after");
        LeaveDayCounter.FindRangeProblem(Tue1, Tue1.AddDays(LeaveDayCounter.MaxRangeDays), false, false).Should().Contain("at most");
        LeaveDayCounter.FindRangeProblem(Tue1, Tue1.AddDays(LeaveDayCounter.MaxRangeDays - 1), false, false).Should().BeNull();
        ((Action)(() => Count(Thu3, Tue1))).Should().Throw<ArgumentException>();
    }

    private static LeaveDayCount Count(DateOnly from, DateOnly to, bool halfDayStart = false, bool halfDayEnd = false) =>
        LeaveDayCounter.Count(from, to, halfDayStart, halfDayEnd, Calendar);

    /// <summary>Friday and Saturday are weekly offs; 16 December is Victory Day.</summary>
    internal static LeaveCalendarDay Calendar(DateOnly date) =>
        date.Month == 12 && date.Day == 16 ? new LeaveCalendarDay(DayType.Holiday, "Victory Day")
        : date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday ? new LeaveCalendarDay(DayType.WeeklyOff)
        : LeaveCalendarDay.Working;
}
