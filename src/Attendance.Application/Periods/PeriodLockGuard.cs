using System.Globalization;
using Attendance.Application.Common.Interfaces;
using Attendance.Shared.Results;

namespace Attendance.Application.Periods;

/// <summary>
/// The guard clause every mutation of attendance data runs before it saves (FR-10.1): a locked month refuses punches,
/// regularizations, leave, OT changes, roster changes and processing. It sits in the handlers, not the UI, so no
/// client, script or job can get round it.
/// </summary>
public static class PeriodLockGuard
{
    /// <summary>Null when no date from <paramref name="from"/> to <paramref name="to"/> is in a locked month; otherwise the refusal.</summary>
    /// <param name="subject">What is being refused, for the message: "a punch", "the roster", "processing".</param>
    public static async Task<Error?> CheckUnlockedAsync(
        this IAttendancePeriodLocks locks, DateOnly from, DateOnly to, string subject, CancellationToken cancellationToken)
    {
        var locked = await locks.FindLockedDatesAsync(from, to, cancellationToken);
        return locked.Count == 0 ? null : PeriodErrors.Locked(locked, subject);
    }

    /// <inheritdoc cref="CheckUnlockedAsync(IAttendancePeriodLocks, DateOnly, DateOnly, string, CancellationToken)"/>
    public static Task<Error?> CheckUnlockedAsync(
        this IAttendancePeriodLocks locks, DateOnly date, string subject, CancellationToken cancellationToken) =>
        locks.CheckUnlockedAsync(date, date, subject, cancellationToken);
}

public static class PeriodErrors
{
    public const string LockedCode = "period.locked";

    public static readonly Error AlreadyLocked = new(
        "period.already_locked", "The month is already locked.", ErrorType.Conflict);

    public static readonly Error NotLocked = new(
        "period.not_locked", "The month isn't locked.", ErrorType.Conflict);

    public static readonly Error NotEnded = new(
        "period.not_ended", "Only a month that has ended can be locked: locking it now would refuse today's punches.", ErrorType.Validation);

    /// <summary>A change refused because it would affect a locked month (FR-10.1).</summary>
    public static Error Locked(IReadOnlyCollection<DateOnly> lockedDates, string subject)
    {
        var months = lockedDates.Select(d => (d.Year, d.Month)).Distinct().Count();
        return new Error(
            LockedCode,
            $"{DescribeMonths(lockedDates)} {(months == 1 ? "is" : "are")} locked for attendance, so {subject} can't change it. HR must unlock the month first.",
            ErrorType.Conflict);
    }

    /// <summary>"November 2026" or "October 2026, November 2026", in date order.</summary>
    public static string DescribeMonths(IEnumerable<DateOnly> dates) =>
        string.Join(", ", dates
            .Select(d => new DateOnly(d.Year, d.Month, 1))
            .Distinct()
            .Order()
            .Select(m => m.ToString("MMMM yyyy", CultureInfo.InvariantCulture)));
}
