using Attendance.Application.Organization;
using Attendance.Domain.Leave;
using Attendance.Domain.Scheduling;

namespace Attendance.Application.Leave;

/// <summary>A leave type and its policy (FR-6.1).</summary>
public sealed record LeaveTypeDto(
    Guid PublicId,
    string Code,
    string Name,
    decimal AnnualEntitlementDays,
    bool IsPaid,
    bool AllowCarryForward,
    decimal MaxCarryForwardDays,
    bool RequiresAttachment,
    int? AttachmentRequiredAfterDays,
    decimal? MinDaysPerApplication,
    decimal? MaxDaysPerApplication,
    int NoticeDays,
    bool AllowHalfDay,
    bool RequiresHrApproval,
    bool IsActive);

/// <summary>A leave type as referenced from a balance or application.</summary>
public sealed record LeaveTypeRef(Guid PublicId, string Code, string Name, bool IsPaid);

/// <summary>One employee's balance of one leave type for one year (FR-6.2).</summary>
/// <param name="AvailableDays">Opening + Accrued + CarriedForward + Adjustment − Taken − Pending.</param>
public sealed record LeaveBalanceDto(
    Guid PublicId,
    EmployeeRef Employee,
    LeaveTypeRef LeaveType,
    int Year,
    decimal OpeningDays,
    decimal AccruedDays,
    decimal CarriedForwardDays,
    decimal AdjustmentDays,
    decimal TakenDays,
    decimal PendingDays,
    decimal AvailableDays);

/// <param name="TotalDays">Working days taken; half days count 0.5.</param>
/// <param name="Reason">Null for a reader who is neither the applicant nor holds <c>leave.approve</c> (it may be medical).</param>
/// <param name="HasAttachment">Download it from <c>…/attachment</c>.</param>
/// <param name="AwaitingLevel">Whose decision it waits for: Manager, Hr, or null once decided or cancelled.</param>
/// <param name="Days">The working days it takes. Kept as history after rejection or cancellation.</param>
/// <param name="Approvals">The workflow trail, oldest first.</param>
public sealed record LeaveApplicationDto(
    Guid PublicId,
    EmployeeRef Employee,
    LeaveTypeRef LeaveType,
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalDays,
    bool IsHalfDayStart,
    bool IsHalfDayEnd,
    string? Reason,
    bool HasAttachment,
    LeaveApplicationStatus Status,
    bool RequiresHrApproval,
    LeaveApprovalLevel? AwaitingLevel,
    DateTime AppliedAtUtc,
    DateTime? CancelledAtUtc,
    string? CancelReason,
    IReadOnlyList<LeaveApplicationDayDto> Days,
    IReadOnlyList<LeaveApprovalDto> Approvals)
{
    /// <summary>
    /// For an application still waiting for a decision, one entry per year its days fall in: the applicant's
    /// balance without it and once it is approved (§4.4's "balance after approval"). Filled by the list and get
    /// queries; null otherwise.
    /// </summary>
    public IReadOnlyList<LeaveBalanceImpactDto>? Balances { get; init; }
}

public sealed record LeaveApplicationDayDto(DateOnly LeaveDate, LeaveDayPortion DayPortion);

/// <param name="Status">What the approver decided at their level.</param>
public sealed record LeaveApprovalDto(
    LeaveApprovalLevel ApprovalLevel,
    EmployeeRef Approver,
    LeaveApprovalDecision Status,
    string? Comment,
    DateTime ActionedAtUtc);

/// <summary>
/// What an application would take and leave, before it is submitted (screen 9's live panel, §4.4): the
/// working days counted, the days excluded and why, the balance after approval, and anything that would stop
/// the submit.
/// </summary>
/// <param name="WorkingDays">Calendar days the leave takes, full or half.</param>
/// <param name="TotalDays">What it costs: full days 1, half days 0.5.</param>
/// <param name="Balances">One entry per calendar year the days fall in (balances are per year).</param>
/// <param name="AttachmentRequired">The leave type asks for a document for an application of this size.</param>
/// <param name="CanSubmit">No problems: submitting the same values (with any required attachment) succeeds, unless something changes meanwhile.</param>
/// <param name="Problems">Every reason the submit would be refused, in the order it checks them.</param>
public sealed record LeavePreviewDto(
    LeaveTypeRef LeaveType,
    DateOnly FromDate,
    DateOnly ToDate,
    int WorkingDays,
    decimal TotalDays,
    IReadOnlyList<LeaveApplicationDayDto> Days,
    IReadOnlyList<LeaveExcludedDayDto> Excluded,
    IReadOnlyList<LeaveBalanceImpactDto> Balances,
    bool AttachmentRequired,
    bool CanSubmit,
    IReadOnlyList<LeaveProblemDto> Problems);

/// <param name="Reason">WeeklyOff or Holiday.</param>
/// <param name="HolidayName">The holiday's name when <paramref name="Reason"/> is Holiday.</param>
public sealed record LeaveExcludedDayDto(DateOnly Date, DayType Reason, string? HolidayName);

/// <param name="AvailableDays">Available now; null when there is no balance for the year.</param>
/// <param name="Days">What this application takes from it.</param>
/// <param name="AvailableAfter">Available once it is approved; null without a balance.</param>
public sealed record LeaveBalanceImpactDto(int Year, decimal? AvailableDays, decimal Days, decimal? AvailableAfter);

public sealed record LeaveProblemDto(string Code, string Message);

/// <param name="Created">Balances opened.</param>
/// <param name="Existing">Employee-type pairs that already had a balance for the year, left as they were.</param>
public sealed record LeaveBalanceInitializationResult(int Year, int Created, int Existing);

/// <summary>A stored attachment, ready to stream.</summary>
public sealed record LeaveAttachment(Stream Content, string ContentType, string FileName);
