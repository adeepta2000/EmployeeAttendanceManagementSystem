using Attendance.Domain.Common;
using Attendance.Domain.Leave;

namespace Attendance.Domain.Notifications;

// The FR-11.2 triggers. Each is an outbox event: stored with the change that raised it and turned into notifications
// after the commit. They carry public keys only, because the rows they name may be new in the same save.

/// <summary>A leave application was submitted and waits for its first decision.</summary>
public sealed record LeaveApplicationSubmitted(Guid ApplicationId) : IOutboxEvent;

/// <summary>A leave application was approved (by the manager or finally) or rejected.</summary>
/// <param name="Status">The status the decision left it in: ManagerApproved, Approved or Rejected.</param>
public sealed record LeaveApplicationDecided(Guid ApplicationId, LeaveApplicationStatus Status) : IOutboxEvent;

/// <summary>A regularization request was raised and waits for a decision.</summary>
public sealed record RegularizationRaised(Guid RegularizationId) : IOutboxEvent;

/// <summary>An overtime record became pending: new, restored, or reset by a recalculation of a decided day.</summary>
public sealed record OvertimeAwaitingApproval(Guid RecordId) : IOutboxEvent;

/// <summary>A manual processing run succeeded or failed. The reader checks its state again, since a failed run may be retried.</summary>
public sealed record ProcessingRunFinished(Guid RunId) : IOutboxEvent;
