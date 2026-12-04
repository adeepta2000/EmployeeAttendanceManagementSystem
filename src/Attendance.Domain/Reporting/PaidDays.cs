using Attendance.Domain.Leave;
using Attendance.Domain.Processing;

namespace Attendance.Domain.Reporting;

/// <summary>
/// How much of a processed day is paid, for the muster roll's "Paid" total (FR-9.2). Pure: no data access.
/// </summary>
/// <remarks>
/// Half-day leave splits a day in two (BR-11): the attended half is paid as work, the leave half only when the
/// leave type is paid. So half-day paid leave plus a half day of attendance is one full paid day, and the same
/// with unpaid leave is half a day.
/// </remarks>
public static class PaidDays
{
    /// <param name="status">The processed day's status.</param>
    /// <param name="leave">The approved leave on the date, or null without leave.</param>
    /// <param name="leaveIsPaid">The leave type's IsPaid; null without leave (treated as paid, as before).</param>
    public static decimal For(AttendanceStatus status, LeaveDayPortion? leave, bool? leaveIsPaid)
    {
        var leaveHalfPaid = leaveIsPaid == false ? 0m : 0.5m;
        var isHalfDayLeave = leave is LeaveDayPortion.FirstHalf or LeaveDayPortion.SecondHalf;

        return status switch
        {
            // Half-day leave plus any attendance is Present: the attended half, plus the leave half if it is paid.
            AttendanceStatus.Present => isHalfDayLeave ? 0.5m + leaveHalfPaid : 1m,

            // With half-day leave and no attendance, only the leave half can be paid. Without leave it is a short
            // day (BR-04), paid as half.
            AttendanceStatus.HalfDay => isHalfDayLeave ? leaveHalfPaid : 0.5m,

            AttendanceStatus.OnLeave => leaveIsPaid == false ? 0m : 1m,
            AttendanceStatus.WeeklyOff or AttendanceStatus.Holiday => 1m,
            _ => 0m,
        };
    }
}
