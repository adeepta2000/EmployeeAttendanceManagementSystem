using Attendance.Domain.Common;
using Attendance.Domain.Organization;

namespace Attendance.Domain.Leave;

/// <summary>
/// One employee's balance of one leave type for one calendar year (FR-6.2). Submitting an application
/// reserves its days as <see cref="PendingDays"/>; approval moves them to <see cref="TakenDays"/>; rejection
/// or cancellation gives them back (BR-13). Reserving first is what stops two applications from spending
/// the same days: the second one sees the first one's reservation.
/// </summary>
/// <remarks>
/// <see cref="AvailableDays"/> is also a computed column in the database, with the same formula (spec §3.2);
/// the entity keeps its own copy current so a handler can check it before saving. <see cref="PendingDays"/>
/// and <see cref="TakenDays"/> are concurrency tokens: of two requests that read the same balance and both
/// change it, the second one's save fails and is retried against the new figures.
/// </remarks>
public sealed class LeaveBalance : BaseEntity, IHasPublicId
{
    // For EF Core and Open.
    private LeaveBalance()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    public long LeaveTypeId { get; private set; }

    public LeaveType LeaveType { get; private set; } = null!;

    public int Year { get; private set; }

    /// <summary>Days granted at the start of the year.</summary>
    public decimal OpeningDays { get; private set; }

    /// <summary>Days earned during the year.</summary>
    public decimal AccruedDays { get; private set; }

    /// <summary>Unused days brought from the previous year (FR-6.1 carry-forward).</summary>
    public decimal CarriedForwardDays { get; private set; }

    /// <summary>Days of approved leave.</summary>
    public decimal TakenDays { get; private set; }

    /// <summary>Days reserved by applications that are submitted but not yet decided (BR-13).</summary>
    public decimal PendingDays { get; private set; }

    /// <summary>HR's manual correction, positive or negative.</summary>
    public decimal AdjustmentDays { get; private set; }

    /// <summary>Opening + Accrued + CarriedForward + Adjustment − Taken − Pending (spec §3.2).</summary>
    public decimal AvailableDays { get; private set; }

    /// <summary>A new balance with nothing taken or pending.</summary>
    /// <exception cref="ArgumentException">A figure is negative (the adjustment may be), or the year is implausible.</exception>
    public static LeaveBalance Open(
        long employeeId,
        LeaveType leaveType,
        int year,
        decimal openingDays,
        decimal accruedDays,
        decimal carriedForwardDays,
        decimal adjustmentDays)
    {
        var balance = new LeaveBalance
        {
            EmployeeId = employeeId,
            LeaveType = leaveType,
            LeaveTypeId = leaveType.Id,
            Year = LeaveYear.Check(year),
        };
        balance.SetEntitlement(openingDays, accruedDays, carriedForwardDays, adjustmentDays);
        return balance;
    }

    /// <summary>
    /// HR sets the granted figures. Taken and pending days are moved only by applications.
    /// </summary>
    /// <exception cref="ArgumentException">A figure is negative (the adjustment may be).</exception>
    /// <exception cref="InvalidOperationException">The new figures would leave less than the days already taken or reserved.</exception>
    public void SetEntitlement(decimal openingDays, decimal accruedDays, decimal carriedForwardDays, decimal adjustmentDays)
    {
        RequireDays(openingDays, nameof(openingDays));
        RequireDays(accruedDays, nameof(accruedDays));
        RequireDays(carriedForwardDays, nameof(carriedForwardDays));
        if (Math.Abs(adjustmentDays) > LeaveType.MaxDays || adjustmentDays != decimal.Round(adjustmentDays, 2))
        {
            throw new ArgumentException($"The adjustment must be within ±{LeaveType.MaxDays} days, to two decimals.", nameof(adjustmentDays));
        }

        var available = openingDays + accruedDays + carriedForwardDays + adjustmentDays - TakenDays - PendingDays;
        if (available < 0 && LeaveType is not { IsPaid: false })
        {
            throw new InvalidOperationException(
                $"Those figures leave {available:0.##} days, less than the {TakenDays + PendingDays:0.##} days already taken or pending.");
        }

        OpeningDays = openingDays;
        AccruedDays = accruedDays;
        CarriedForwardDays = carriedForwardDays;
        AdjustmentDays = adjustmentDays;
        Recompute();
    }

    /// <summary>Whether <paramref name="days"/> more days can be reserved: always for unpaid leave.</summary>
    public bool CanReserve(decimal days, bool isPaid) => !isPaid || days <= AvailableDays;

    /// <summary>A submitted application reserves its days (BR-13).</summary>
    /// <exception cref="InvalidOperationException">Paid leave and fewer than <paramref name="days"/> available.</exception>
    public void Reserve(decimal days, bool isPaid)
    {
        RequirePositive(days);
        if (!CanReserve(days, isPaid))
        {
            throw new InvalidOperationException($"Only {AvailableDays:0.##} days are available, not {days:0.##}.");
        }

        PendingDays += days;
        Recompute();
    }

    /// <summary>An application was approved: its reserved days become taken (BR-13).</summary>
    public void ConfirmReserved(decimal days)
    {
        TakeFromPending(days);
        TakenDays += days;
        Recompute();
    }

    /// <summary>A pending application was rejected or withdrawn: its reserved days are free again.</summary>
    public void ReleaseReserved(decimal days)
    {
        TakeFromPending(days);
        Recompute();
    }

    /// <summary>Approved leave was cancelled: its taken days are free again (FR-6.7).</summary>
    /// <exception cref="InvalidOperationException">Fewer days are taken than are being given back.</exception>
    public void RestoreTaken(decimal days)
    {
        RequirePositive(days);
        if (days > TakenDays)
        {
            throw new InvalidOperationException($"Only {TakenDays:0.##} days are taken, not {days:0.##}.");
        }

        TakenDays -= days;
        Recompute();
    }

    private void TakeFromPending(decimal days)
    {
        RequirePositive(days);
        if (days > PendingDays)
        {
            throw new InvalidOperationException($"Only {PendingDays:0.##} days are pending, not {days:0.##}.");
        }

        PendingDays -= days;
    }

    private void Recompute() =>
        AvailableDays = OpeningDays + AccruedDays + CarriedForwardDays + AdjustmentDays - TakenDays - PendingDays;

    private static void RequireDays(decimal days, string name)
    {
        if (days < 0 || days > LeaveType.MaxDays || days != decimal.Round(days, 2))
        {
            throw new ArgumentException($"Days must be from 0 to {LeaveType.MaxDays}, to two decimals.", name);
        }
    }

    private static void RequirePositive(decimal days)
    {
        if (days <= 0 || days % LeaveDayCounter.HalfDay != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(days), days, "Leave days are a positive number of half days.");
        }
    }
}

/// <summary>The calendar years leave balances are kept for.</summary>
public static class LeaveYear
{
    public const int Earliest = 2000;
    public const int Latest = 2099;

    /// <exception cref="ArgumentOutOfRangeException">Outside <see cref="Earliest"/>…<see cref="Latest"/>.</exception>
    public static int Check(int year) => year is >= Earliest and <= Latest
        ? year
        : throw new ArgumentOutOfRangeException(nameof(year), year, $"The year must be from {Earliest} to {Latest}.");
}
