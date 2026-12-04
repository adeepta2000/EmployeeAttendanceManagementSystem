using Attendance.Domain.Leave;
using Attendance.Domain.Processing;
using Attendance.Domain.Reporting;
using FluentAssertions;

namespace Attendance.Domain.Tests.Reporting;

public sealed class PaidDaysTests
{
    [Theory]
    [InlineData(LeaveDayPortion.FirstHalf)]
    [InlineData(LeaveDayPortion.SecondHalf)]
    public void Half_day_paid_leave_plus_a_half_day_of_attendance_is_one_full_paid_day_BR11(LeaveDayPortion portion)
    {
        // The calculator makes this day Present (AttendanceCalculatorTests, BR-11); here it is paid in full.
        PaidDays.For(AttendanceStatus.Present, portion, leaveIsPaid: true).Should().Be(1m);
    }

    [Theory]
    [InlineData(LeaveDayPortion.FirstHalf)]
    [InlineData(LeaveDayPortion.SecondHalf)]
    public void Half_day_unpaid_leave_plus_a_half_day_of_attendance_is_half_a_paid_day(LeaveDayPortion portion)
    {
        PaidDays.For(AttendanceStatus.Present, portion, leaveIsPaid: false).Should().Be(0.5m);
    }

    [Theory]
    [InlineData(true, 0.5)]
    [InlineData(false, 0)]
    public void Half_day_leave_without_attendance_pays_only_the_leave_half(bool leaveIsPaid, decimal expected)
    {
        PaidDays.For(AttendanceStatus.HalfDay, LeaveDayPortion.FirstHalf, leaveIsPaid).Should().Be(expected);
    }

    [Fact]
    public void A_short_day_without_leave_is_half_a_paid_day_BR04()
    {
        PaidDays.For(AttendanceStatus.HalfDay, leave: null, leaveIsPaid: null).Should().Be(0.5m);
    }

    [Theory]
    [InlineData(AttendanceStatus.Present, 1)]
    [InlineData(AttendanceStatus.WeeklyOff, 1)]
    [InlineData(AttendanceStatus.Holiday, 1)]
    [InlineData(AttendanceStatus.Absent, 0)]
    [InlineData(AttendanceStatus.Pending, 0)]
    public void Days_without_leave(AttendanceStatus status, decimal expected)
    {
        PaidDays.For(status, leave: null, leaveIsPaid: null).Should().Be(expected);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void A_full_day_of_leave_is_paid_only_for_a_paid_leave_type(bool leaveIsPaid, decimal expected)
    {
        PaidDays.For(AttendanceStatus.OnLeave, LeaveDayPortion.Full, leaveIsPaid).Should().Be(expected);
    }
}
