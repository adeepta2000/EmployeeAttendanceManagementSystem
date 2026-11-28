namespace Attendance.Domain.Leave;

/// <summary>
/// How much of one day an approved leave covers (spec §3.2 LeaveApplicationDays.DayPortion, FR-6.3).
/// Persisted as TINYINT, so never renumber existing members. Zero is deliberately unused.
/// </summary>
public enum LeaveDayPortion : byte
{
    Full = 1,

    /// <summary>The first half of the shift is leave; the employee is expected from mid-shift.</summary>
    FirstHalf = 2,

    /// <summary>The second half of the shift is leave; the employee may leave at mid-shift.</summary>
    SecondHalf = 3,
}
