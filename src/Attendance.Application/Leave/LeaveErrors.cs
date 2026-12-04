using Attendance.Domain.Leave;
using Attendance.Shared.Results;

namespace Attendance.Application.Leave;

public static class LeaveTypeErrors
{
    public static readonly Error NotFound = new("leave_type.not_found", "The leave type was not found.", ErrorType.NotFound);

    public static Error CodeTaken(string code) =>
        new("leave_type.code_taken", $"Leave type code '{code}' is already in use.", ErrorType.Conflict);
}

public static class LeaveBalanceErrors
{
    /// <summary>Also returned for an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error EmployeeNotFound = new(
        "leave_balance.employee_not_found", "The employee was not found.", ErrorType.Validation);

    public static readonly Error LeaveTypeNotFound = new(
        "leave_balance.leave_type_not_found", "The leave type was not found.", ErrorType.Validation);

    public static Error Invalid(string message) => new("leave_balance.invalid", message, ErrorType.Validation);

    /// <summary>
    /// Separation of duties (spec §2.6 "Insecure design", in the spirit of BR-09): nobody sets their own granted days,
    /// even with <c>leave.configure</c> and company scope.
    /// </summary>
    public static readonly Error SelfChange = new(
        "leave_balance.self_change", "You can't change your own leave balance. Ask someone else in HR.", ErrorType.Forbidden);
}

public static class LeaveErrors
{
    public const string InvalidRangeCode = "leave.invalid_range";
    public const string TypeInactiveCode = "leave.type_inactive";
    public const string OutsideEmploymentCode = "leave.outside_employment";
    public const string NoBalanceCode = "leave.no_balance";
    public const string InsufficientBalanceCode = "leave.insufficient_balance";
    public const string OverlapCode = "leave.overlap";
    public const string PeriodLockedCode = "leave.period_locked";

    /// <summary>Also returned for an application of an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error NotFound = new("leave.not_found", "The leave application was not found.", ErrorType.NotFound);

    public static readonly Error AttachmentNotFound = new(
        "leave.attachment_not_found", "The leave application has no attachment.", ErrorType.NotFound);

    public static readonly Error LeaveTypeNotFound = new(
        "leave.leave_type_not_found", "The leave type was not found.", ErrorType.Validation);

    public static readonly Error NoEmployeeRecord = new(
        "leave.no_employee_record", "Your account isn't linked to an active employee record.", ErrorType.Forbidden);

    /// <summary>BR-09: nobody decides their own application, whatever roles or scope they hold.</summary>
    public static readonly Error SelfApproval = new(
        "leave.self_approval", "You can't approve or reject your own leave application.", ErrorType.Forbidden);

    public static readonly Error HrApprovalRequired = new(
        "leave.hr_approval_required", "This application is waiting for HR. Only HR can decide it now.", ErrorType.Forbidden);

    public static readonly Error SameApprover = new(
        "leave.same_approver", "You approved this application as its manager; someone else in HR approves it now.", ErrorType.Forbidden);

    public static readonly Error NotAllowedToCancel = new(
        "leave.cancel_forbidden", "Only the applicant, or an approver of their leave, can cancel this application.", ErrorType.Forbidden);

    public static readonly Error CancelReasonRequired = new(
        "leave.cancel_reason_required", "Say why approved leave is being cancelled.", ErrorType.Validation);

    public static Error InvalidAttachment(string message) => new("leave.invalid_attachment", message, ErrorType.Validation);

    public static Error NotAwaitingDecision(LeaveApplicationStatus status) => new(
        "leave.not_pending", $"The application is already {Describe(status)}.", ErrorType.Conflict);

    public static Error NotCancellable(LeaveApplicationStatus status) => new(
        "leave.not_cancellable", $"The application is already {Describe(status)}.", ErrorType.Conflict);

    public static Error PeriodLocked(IReadOnlyList<DateOnly> lockedDates) => new(
        PeriodLockedCode,
        $"{Months(lockedDates)} {(lockedDates.Select(d => (d.Year, d.Month)).Distinct().Count() == 1 ? "is" : "are")} locked for attendance, so leave there can't change (BR-08). Ask HR.",
        ErrorType.Conflict);

    /// <summary>The submit error for a problem the planner found.</summary>
    public static Error FromProblem(LeaveProblem problem) => new(
        problem.Code,
        problem.Message,
        problem.Code is OverlapCode or PeriodLockedCode ? ErrorType.Conflict : ErrorType.Validation);

    internal static string Months(IEnumerable<DateOnly> dates) =>
        string.Join(", ", dates.Select(d => new DateOnly(d.Year, d.Month, 1)).Distinct().Select(m => m.ToString("MMMM yyyy")));

    private static string Describe(LeaveApplicationStatus status) => status switch
    {
        LeaveApplicationStatus.ManagerApproved => "approved by the manager",
        _ => status.ToString().ToLowerInvariant(),
    };
}
