namespace Attendance.Application.Common.Interfaces;

/// <summary>
/// Which attendance dates are in a locked month (FR-10.1): after HR locks a month, no punch, regularization,
/// leave or OT change may affect it (BR-08 for leave).
/// </summary>
/// <remarks>
/// Backed by AttendancePeriods. Every handler that changes attendance data asks it before saving, through
/// <c>PeriodLockGuard.CheckUnlockedAsync</c> (or a module error of its own, as leave and OT decisions have).
/// </remarks>
public interface IAttendancePeriodLocks
{
    /// <summary>The dates from <paramref name="from"/> to <paramref name="to"/>, inclusive, that are in a locked month, in order.</summary>
    Task<IReadOnlyList<DateOnly>> FindLockedDatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
