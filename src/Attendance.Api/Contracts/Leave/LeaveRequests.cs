using Attendance.Application.Leave.Applications;
using Attendance.Application.Leave.Balances;
using Attendance.Application.Leave.LeaveTypes;
using Attendance.Domain.Leave;

namespace Attendance.Api.Contracts.Leave;

// Request bodies are separate from the commands: the applicant is always the caller, and a PublicId comes
// from the route. Binding the commands directly would let a body set them.

/// <param name="AttachmentRequiredAfterDays">With <paramref name="RequiresAttachment"/>: only applications of more days need one; omit for all.</param>
/// <param name="MinDaysPerApplication">Whole or half days; omit for no minimum.</param>
/// <param name="NoticeDays">Calendar days' notice before the first day; 0 also allows applying afterwards.</param>
/// <param name="RequiresHrApproval">HR approves after the reporting manager (FR-6.5).</param>
public sealed record LeaveTypeRequest(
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
    bool RequiresHrApproval)
{
    public CreateLeaveTypeCommand ToCreateCommand() => new(
        Code, Name, AnnualEntitlementDays, IsPaid, AllowCarryForward, MaxCarryForwardDays, RequiresAttachment,
        AttachmentRequiredAfterDays, MinDaysPerApplication, MaxDaysPerApplication, NoticeDays, AllowHalfDay, RequiresHrApproval);

    public UpdateLeaveTypeCommand ToUpdateCommand(Guid publicId) => new(
        publicId, Code, Name, AnnualEntitlementDays, IsPaid, AllowCarryForward, MaxCarryForwardDays, RequiresAttachment,
        AttachmentRequiredAfterDays, MinDaysPerApplication, MaxDaysPerApplication, NoticeDays, AllowHalfDay, RequiresHrApproval);
}

/// <param name="EmployeeId">PublicId of an employee in your scope.</param>
/// <param name="LeaveTypeId">PublicId of the leave type.</param>
/// <param name="AdjustmentDays">A manual correction; may be negative.</param>
public sealed record SetLeaveBalanceRequest(
    Guid EmployeeId,
    Guid LeaveTypeId,
    int Year,
    decimal OpeningDays,
    decimal AccruedDays,
    decimal CarriedForwardDays,
    decimal AdjustmentDays)
{
    public SetLeaveBalanceCommand ToCommand() =>
        new(EmployeeId, LeaveTypeId, Year, OpeningDays, AccruedDays, CarriedForwardDays, AdjustmentDays);
}

/// <param name="LeaveTypeId">One leave type; omit for every active one.</param>
public sealed record InitializeLeaveBalancesRequest(int Year, Guid? LeaveTypeId)
{
    public InitializeLeaveBalancesCommand ToCommand() => new(Year, LeaveTypeId);
}

/// <param name="EmployeeId">PublicId of one employee in your scope; omit for everyone you can see.</param>
public sealed record LeaveBalanceListRequest(
    int Year,
    Guid? EmployeeId,
    Guid? LeaveTypeId,
    int Page = 1,
    int PageSize = ListLeaveBalancesQuery.DefaultPageSize)
{
    public ListLeaveBalancesQuery ToQuery() => new(Year, EmployeeId, LeaveTypeId, Page, PageSize);
}

/// <summary>
/// A leave application as multipart/form-data, so it can carry its attachment in the same request.
/// </summary>
/// <param name="IsHalfDayStart">The leave starts at mid-shift on the first day.</param>
/// <param name="IsHalfDayEnd">You are back at mid-shift on the last day.</param>
/// <param name="Attachment">Optional: a PDF, PNG or JPEG of at most 5 MB.</param>
public sealed class SubmitLeaveApplicationForm
{
    public Guid LeaveTypeId { get; init; }

    public DateOnly FromDate { get; init; }

    public DateOnly ToDate { get; init; }

    public bool IsHalfDayStart { get; init; }

    public bool IsHalfDayEnd { get; init; }

    /// <remarks>Nullable so a blank value reaches the validator, which reports it like every other field.</remarks>
    public string? Reason { get; init; }

    public IFormFile? Attachment { get; init; }
}

/// <summary>The same fields as an application, without the reason and attachment.</summary>
public sealed record PreviewLeaveApplicationRequest(
    Guid LeaveTypeId,
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsHalfDayStart,
    bool IsHalfDayEnd)
{
    public PreviewLeaveApplicationQuery ToQuery() => new(LeaveTypeId, FromDate, ToDate, IsHalfDayStart, IsHalfDayEnd);
}

/// <param name="Comment">Optional when approving; required when rejecting.</param>
public sealed record LeaveDecisionRequest(string? Comment);

/// <param name="Reason">Required when cancelling approved leave.</param>
public sealed record CancelLeaveApplicationRequest(string? Reason);

/// <param name="EmployeeId">PublicId of one employee in your scope.</param>
/// <param name="Status">Pending for a manager's inbox, ManagerApproved for HR's.</param>
/// <param name="FromDate">With <paramref name="ToDate"/>: applications whose dates share a day with the range.</param>
/// <param name="AwaitingMe">Your approvals inbox: only what you can decide now, soonest first.</param>
public sealed record LeaveApplicationListRequest(
    Guid? EmployeeId,
    LeaveApplicationStatus? Status,
    Guid? LeaveTypeId,
    DateOnly? FromDate,
    DateOnly? ToDate,
    int Page = 1,
    int PageSize = ListLeaveApplicationsQuery.DefaultPageSize,
    bool AwaitingMe = false)
{
    public ListLeaveApplicationsQuery ToQuery() => new(EmployeeId, Status, LeaveTypeId, FromDate, ToDate, Page, PageSize, AwaitingMe);
}
