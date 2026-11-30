using Attendance.Application.Common.Interfaces;

namespace Attendance.Infrastructure.Periods;

/// <summary>
/// Until the period-lock module (AttendancePeriods, FR-10, Phase 6) exists, no month is locked. Replace this
/// registration with the real lookup then; callers already ask.
/// </summary>
internal sealed class NoAttendancePeriodLocks : IAttendancePeriodLocks
{
    public Task<IReadOnlyList<DateOnly>> FindLockedDatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DateOnly>>([]);
}
