namespace Attendance.Application.Common.Interfaces;

/// <summary>
/// Which attendance dates are in a locked month (FR-10.1): after HR locks a month, no punch, regularization,
/// leave or OT change may affect it (BR-08 for leave).
/// </summary>
/// <remarks>
/// The period-lock module (AttendancePeriods, Phase 6) isn't built yet, so the registered implementation
/// reports no locked date. The leave module already asks, so locking needs no change there.
/// </remarks>
public interface IAttendancePeriodLocks
{
    /// <summary>The dates from <paramref name="from"/> to <paramref name="to"/>, inclusive, that are in a locked month, in order.</summary>
    Task<IReadOnlyList<DateOnly>> FindLockedDatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
