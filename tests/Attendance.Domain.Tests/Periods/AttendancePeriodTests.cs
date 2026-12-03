using Attendance.Domain.Periods;
using FluentAssertions;

namespace Attendance.Domain.Tests.Periods;

public sealed class AttendancePeriodTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 6, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 12, 3);

    [Fact]
    public void A_month_that_has_ended_locks_and_covers_its_dates()
    {
        var period = AttendancePeriod.Lock(2026, 11, lockedByUserId: 7, Now, Today);

        period.IsLocked.Should().BeTrue();
        period.LockedById.Should().Be(7);
        period.LockedAtUtc.Should().Be(Now);
        period.FirstDate.Should().Be(new DateOnly(2026, 11, 1));
        period.LastDate.Should().Be(new DateOnly(2026, 11, 30));
        period.Covers(new DateOnly(2026, 11, 30)).Should().BeTrue();
        period.Covers(new DateOnly(2026, 12, 1)).Should().BeFalse();
    }

    [Theory]
    [InlineData(2026, 12, "2026-12-03", "Only a month that has ended can be locked.")]
    [InlineData(2026, 11, "2026-11-30", "Only a month that has ended can be locked.")]
    [InlineData(1999, 12, "2026-12-03", "The month is out of range.")]
    public void A_month_still_running_or_out_of_range_cannot_be_locked(int year, int month, string today, string problem)
    {
        var lockIt = () => AttendancePeriod.Lock(year, month, 7, Now, DateOnly.Parse(today));

        lockIt.Should().Throw<InvalidOperationException>().WithMessage(problem);
    }

    [Fact]
    public void A_locked_month_cannot_be_locked_again()
    {
        var period = AttendancePeriod.Lock(2026, 10, 7, Now, Today);

        period.FindLockProblem(Today).Should().Be("The month is already locked.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Unlocking_needs_a_reason_FR_10_2(string reason)
    {
        var period = AttendancePeriod.Lock(2026, 10, 7, Now, Today);

        var unlock = () => period.Unlock(8, Now, reason);

        unlock.Should().Throw<ArgumentException>();
        period.IsLocked.Should().BeTrue();
    }

    [Fact]
    public void Unlocking_keeps_who_why_and_when_and_the_month_can_be_locked_again()
    {
        var period = AttendancePeriod.Lock(2026, 10, 7, Now, Today);

        period.Unlock(8, Now.AddHours(1), "  Late device export  ");

        period.Status.Should().Be(AttendancePeriodStatus.Open);
        period.UnlockedById.Should().Be(8);
        period.UnlockedAtUtc.Should().Be(Now.AddHours(1));
        period.UnlockReason.Should().Be("Late device export");

        period.Lock(7, Now.AddHours(2), Today);
        period.IsLocked.Should().BeTrue();
        period.LockedAtUtc.Should().Be(Now.AddHours(2));
    }

    [Fact]
    public void An_open_month_cannot_be_unlocked()
    {
        var period = AttendancePeriod.Lock(2026, 10, 7, Now, Today);
        period.Unlock(8, Now, "Fix");

        var unlock = () => period.Unlock(8, Now, "Again");

        unlock.Should().Throw<InvalidOperationException>();
    }
}
