using Attendance.Domain.Common;

namespace Attendance.Domain.Processing;

/// <summary>
/// An input of attendance processing changed for these employees between <see cref="From"/> and
/// <see cref="To"/> (inclusive), so any of those dates already processed must be processed again (FR-2.5,
/// spec §2.7). Raising it for a date that was never processed is harmless: the handler skips it, and
/// processing is idempotent (FR-4.5).
/// </summary>
/// <param name="EmployeeIds">Internal employee IDs. The event never leaves the process.</param>
public sealed record AttendanceRecalculationRequested(
    IReadOnlyList<long> EmployeeIds,
    DateOnly From,
    DateOnly To,
    RecalculationReason Reason) : IDomainEvent;

/// <summary>Why a recalculation was requested.</summary>
public enum RecalculationReason
{
    RosterChanged = 1,

    /// <summary>An approved regularization now overlays the raw punches of the date (FR-3.5, BR-10).</summary>
    RegularizationApproved = 2,

    /// <summary>A device import added punches to dates that may already be processed (FR-3.3).</summary>
    PunchesImported = 3,

    /// <summary>Leave was finally approved, so its dates become OnLeave (FR-6.6).</summary>
    LeaveApproved = 4,

    /// <summary>Approved leave was cancelled, so its dates are attendance days again (FR-6.7).</summary>
    LeaveCancelled = 5,

    /// <summary>An OT authorization was raised, changed or cancelled, so the date's pre-approved OT changes (FR-5.5).</summary>
    OvertimeAuthorizationChanged = 6,
}
