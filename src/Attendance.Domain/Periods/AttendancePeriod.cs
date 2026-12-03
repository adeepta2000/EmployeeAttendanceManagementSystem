using Attendance.Domain.Common;
using Attendance.Domain.Identity;

namespace Attendance.Domain.Periods;

/// <summary>
/// One attendance month and whether it is locked (FR-10, spec §3.2 AttendancePeriods). Once HR locks a month, no
/// punch, regularization, leave, OT change or processing run may affect its dates (FR-10.1); unlocking it again
/// needs <c>period.unlock</c> and a reason (FR-10.2).
/// </summary>
/// <remarks>
/// A month without a row is open. A row is created the first time the month is locked and kept from then on:
/// unlocking sets it back to <see cref="AttendancePeriodStatus.Open"/>, so <see cref="UnlockReason"/> keeps the
/// latest reason. The audit log has the full history of every lock and unlock.
/// </remarks>
public sealed class AttendancePeriod : BaseEntity, IHasPublicId
{
    public const int UnlockReasonMaxLength = 500;

    // For EF Core and Lock.
    private AttendancePeriod()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public int Year { get; private set; }

    /// <summary>1 to 12.</summary>
    public int Month { get; private set; }

    public AttendancePeriodStatus Status { get; private set; }

    public bool IsLocked => Status == AttendancePeriodStatus.Locked;

    /// <summary>Who locked the month last; kept after an unlock.</summary>
    public long? LockedById { get; private set; }

    public User? LockedBy { get; private set; }

    public DateTime? LockedAtUtc { get; private set; }

    /// <summary>Who unlocked the month last; null if it was never unlocked.</summary>
    public long? UnlockedById { get; private set; }

    public User? UnlockedBy { get; private set; }

    public DateTime? UnlockedAtUtc { get; private set; }

    /// <summary>The reason given at the last unlock (FR-10.2).</summary>
    public string? UnlockReason { get; private set; }

    public DateOnly FirstDate => new(Year, Month, 1);

    public DateOnly LastDate => FirstDate.AddMonths(1).AddDays(-1);

    /// <summary>A new row for a month that is locked for the first time.</summary>
    /// <param name="today">Today in Asia/Dhaka: only a month that has ended can be locked.</param>
    public static AttendancePeriod Lock(int year, int month, long lockedByUserId, DateTime nowUtc, DateOnly today)
    {
        var period = new AttendancePeriod { Year = year, Month = month, Status = AttendancePeriodStatus.Open };
        if (period.FindLockProblem(today) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        period.Lock(lockedByUserId, nowUtc, today);
        return period;
    }

    /// <summary>Why this month can't be locked today, or null if it can.</summary>
    public string? FindLockProblem(DateOnly today)
    {
        if (Year is < 2000 or > 2099 || Month is < 1 or > 12)
        {
            return "The month is out of range.";
        }

        if (IsLocked)
        {
            return "The month is already locked.";
        }

        // Locking a month still running would refuse today's punches.
        return LastDate >= today ? "Only a month that has ended can be locked." : null;
    }

    /// <exception cref="InvalidOperationException">The month is locked already or hasn't ended.</exception>
    public void Lock(long lockedByUserId, DateTime nowUtc, DateOnly today)
    {
        RequireUtc(nowUtc);
        if (FindLockProblem(today) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        Status = AttendancePeriodStatus.Locked;
        LockedById = lockedByUserId;
        LockedAtUtc = nowUtc;
    }

    /// <exception cref="InvalidOperationException">The month isn't locked.</exception>
    /// <exception cref="ArgumentException">The reason is blank.</exception>
    public void Unlock(long unlockedByUserId, DateTime nowUtc, string reason)
    {
        RequireUtc(nowUtc);
        if (!IsLocked)
        {
            throw new InvalidOperationException("The month isn't locked.");
        }

        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Unlocking needs a reason (FR-10.2).", nameof(reason));
        }

        Status = AttendancePeriodStatus.Open;
        UnlockedById = unlockedByUserId;
        UnlockedAtUtc = nowUtc;
        UnlockReason = trimmed.Length > UnlockReasonMaxLength ? trimmed[..UnlockReasonMaxLength] : trimmed;
    }

    public bool Covers(DateOnly date) => date.Year == Year && date.Month == Month;

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Times must be UTC.", nameof(value));
        }
    }
}

/// <summary>Persisted as TINYINT, so never renumber existing members. Zero is deliberately unused.</summary>
public enum AttendancePeriodStatus : byte
{
    Open = 1,

    /// <summary>In §3.2's list, for a month being closed; nothing sets it yet, and it doesn't refuse changes.</summary>
    Processing = 2,

    Locked = 3,
}
