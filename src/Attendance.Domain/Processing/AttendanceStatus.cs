namespace Attendance.Domain.Processing;

/// <summary>
/// The outcome of one processed employee-date (FR-4.3, spec §3.2 AttendanceDaily.Status). It describes the
/// whole day as payroll counts it: <see cref="Present"/> is a full paid day, <see cref="HalfDay"/> half of one,
/// <see cref="Absent"/> none. Persisted as TINYINT, so never renumber existing members. Zero is deliberately unused.
/// </summary>
public enum AttendanceStatus : byte
{
    /// <summary>
    /// Attended a full day; also a half-day leave plus attendance in the other half (BR-11), and a day with
    /// punches whose worked time can't be told yet because a punch is missing (flagged as an anomaly).
    /// </summary>
    Present = 1,

    /// <summary>A working day with no punch, no leave and no attendance to show for it (BR-01).</summary>
    Absent = 2,

    /// <summary>
    /// Worked less than the shift's half-day threshold (BR-04), or a half-day leave with no attendance in the
    /// other half.
    /// </summary>
    HalfDay = 3,

    /// <summary>A full day of approved leave.</summary>
    OnLeave = 4,

    /// <summary>The employee's weekly off. Any work on it is OT (BR-06).</summary>
    WeeklyOff = 5,

    /// <summary>A public holiday at the employee's work location. Any work on it is OT (BR-06).</summary>
    Holiday = 6,

    /// <summary>The day isn't closed yet: a punch could still be attributed to it.</summary>
    Pending = 7,
}
