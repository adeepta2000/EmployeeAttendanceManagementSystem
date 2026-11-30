using Attendance.Domain.Leave;
using FluentAssertions;

namespace Attendance.Domain.Tests.Leave;

/// <summary>A year's balance (FR-6.2) and its moves under BR-13: reserve on submit, take on approval, give back otherwise.</summary>
public sealed class LeaveBalanceTests
{
    [Fact]
    public void Available_is_opening_plus_accrued_plus_carried_forward_plus_adjustment_less_taken_and_pending()
    {
        var balance = Open(opening: 10, accrued: 1.5m, carried: 3, adjustment: -0.5m);

        balance.AvailableDays.Should().Be(14);

        balance.Reserve(2.5m, isPaid: true);
        balance.PendingDays.Should().Be(2.5m);
        balance.AvailableDays.Should().Be(11.5m);

        balance.ConfirmReserved(2.5m);
        balance.PendingDays.Should().Be(0);
        balance.TakenDays.Should().Be(2.5m);
        balance.AvailableDays.Should().Be(11.5m, "approval moves days from pending to taken; available stays");
    }

    [Fact]
    public void A_reservation_holds_the_days_so_a_second_application_cant_spend_them_BR_13()
    {
        var balance = Open(opening: 5);
        balance.Reserve(4, isPaid: true);

        balance.CanReserve(2, isPaid: true).Should().BeFalse();
        balance.Invoking(b => b.Reserve(2, isPaid: true)).Should().Throw<InvalidOperationException>().WithMessage("Only 1 days*");
        balance.CanReserve(1, isPaid: true).Should().BeTrue();
    }

    [Fact]
    public void Rejection_and_cancellation_give_the_days_back()
    {
        var balance = Open(opening: 5);
        balance.Reserve(3, isPaid: true);

        balance.ReleaseReserved(3);
        balance.AvailableDays.Should().Be(5);

        balance.Reserve(2, isPaid: true);
        balance.ConfirmReserved(2);
        balance.RestoreTaken(2);
        balance.AvailableDays.Should().Be(5);
        balance.TakenDays.Should().Be(0);
    }

    [Fact]
    public void Moves_never_take_pending_or_taken_below_zero()
    {
        var balance = Open(opening: 5);
        balance.Reserve(1, isPaid: true);

        balance.Invoking(b => b.ConfirmReserved(2)).Should().Throw<InvalidOperationException>();
        balance.Invoking(b => b.ReleaseReserved(1.5m)).Should().Throw<InvalidOperationException>();
        balance.Invoking(b => b.RestoreTaken(1)).Should().Throw<InvalidOperationException>();
        balance.Invoking(b => b.Reserve(0.3m, isPaid: true)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Unpaid_leave_is_recorded_even_beyond_the_balance()
    {
        var balance = LeaveBalance.Open(1, LeaveApplicationTests.LeaveType(isPaid: false), 2026, 0, 0, 0, 0);

        balance.Reserve(3, isPaid: false);

        balance.AvailableDays.Should().Be(-3);
    }

    [Fact]
    public void HR_cant_grant_less_than_is_already_taken_or_pending()
    {
        var balance = Open(opening: 10);
        balance.Reserve(4, isPaid: true);

        balance.Invoking(b => b.SetEntitlement(3, 0, 0, 0)).Should().Throw<InvalidOperationException>();
        balance.SetEntitlement(4, 0, 0, 0);
        balance.AvailableDays.Should().Be(0);
        balance.Invoking(b => b.SetEntitlement(-1, 0, 0, 0)).Should().Throw<ArgumentException>();
    }

    private static LeaveBalance Open(decimal opening, decimal accrued = 0, decimal carried = 0, decimal adjustment = 0) =>
        LeaveBalance.Open(1, LeaveApplicationTests.LeaveType(), 2026, opening, accrued, carried, adjustment);
}
