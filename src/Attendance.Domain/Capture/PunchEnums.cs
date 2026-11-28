namespace Attendance.Domain.Capture;

/// <summary>
/// The direction of a raw punch (spec §3.2 PunchLogs.PunchType). Persisted as TINYINT, so never renumber
/// existing members. Zero is deliberately unused.
/// </summary>
public enum PunchType : byte
{
    In = 1,
    Out = 2,

    /// <summary>A device that doesn't record direction; processing pairs such punches by order.</summary>
    Unknown = 3,
}

/// <summary>
/// Where a raw punch came from (spec §3.2 PunchLogs.Source). Persisted as TINYINT, so never renumber
/// existing members. Zero is deliberately unused.
/// </summary>
public enum PunchSource : byte
{
    /// <summary>Punched in a browser (FR-3.1).</summary>
    Web = 1,

    /// <summary>Punched on a phone (FR-3.1).</summary>
    Mobile = 2,

    /// <summary>Pushed by a biometric device directly. Not used yet: devices arrive as file imports.</summary>
    Device = 3,

    /// <summary>Read from a biometric device export file (FR-3.3).</summary>
    Import = 4,

    /// <summary>Entered by HR on someone's behalf. Not used yet.</summary>
    Manual = 5,
}
