using Attendance.Application.Overtime.Authorizations;
using Attendance.Application.Overtime.Records;
using Attendance.Application.Overtime.Rules;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;

namespace Attendance.Api.Contracts.Overtime;

// Request bodies are separate from the commands: a PublicId comes from the route, and the manager or approver is
// always the caller. Binding the commands directly would let a body set them.

/// <param name="DepartmentId">PublicId of the department; omit for the company-wide default.</param>
/// <param name="Multiplier">What an OT minute is worth on this day type, e.g. 1.5.</param>
/// <param name="MinimumMinutes">On a working day, OT starts this long after the shift ends (BR-05); on a day off, the least worked time that earns OT (BR-06).</param>
/// <param name="RoundingMinutes">The rounding step; 0 for none.</param>
/// <param name="DailyCapMinutes">Omit for no daily cap. OT above it is recorded in full and flagged (BR-07).</param>
/// <param name="MonthlyCapMinutes">Omit for no monthly cap. Days past it are recorded in full and flagged (FR-5.4).</param>
/// <param name="RequiresPreApproval">Pre-approved mode (FR-5.5): only OT authorized before the day counts.</param>
/// <param name="EffectiveTo">The last date it applies; omit for open-ended.</param>
public sealed record OvertimeRuleRequest(
    string Name,
    Guid? DepartmentId,
    DayType DayType,
    decimal Multiplier,
    int MinimumMinutes,
    int RoundingMinutes,
    OvertimeRoundingMode RoundingMode,
    int? DailyCapMinutes,
    int? MonthlyCapMinutes,
    bool RequiresPreApproval,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo)
{
    public CreateOvertimeRuleCommand ToCreateCommand() => new(
        Name, DepartmentId, DayType, Multiplier, MinimumMinutes, RoundingMinutes, RoundingMode, DailyCapMinutes,
        MonthlyCapMinutes, RequiresPreApproval, EffectiveFrom, EffectiveTo);

    public UpdateOvertimeRuleCommand ToUpdateCommand(Guid publicId) => new(
        publicId, Name, DepartmentId, DayType, Multiplier, MinimumMinutes, RoundingMinutes, RoundingMode, DailyCapMinutes,
        MonthlyCapMinutes, RequiresPreApproval, EffectiveFrom, EffectiveTo);
}

/// <param name="EmployeeId">PublicId of an active employee in your scope, not yourself.</param>
/// <param name="AuthorizationDate">Today or later (Asia/Dhaka): OT is authorized before the day.</param>
public sealed record RaiseOvertimeAuthorizationRequest(Guid EmployeeId, DateOnly AuthorizationDate, int AuthorizedMinutes, string Reason)
{
    public RaiseOvertimeAuthorizationCommand ToCommand() => new(EmployeeId, AuthorizationDate, AuthorizedMinutes, Reason ?? string.Empty);
}

/// <param name="EmployeeIds">PublicIds of 1 to 100 active employees in your scope, not yourself.</param>
/// <param name="AuthorizationDate">Today or later (Asia/Dhaka).</param>
public sealed record RaiseOvertimeAuthorizationsRequest(
    IReadOnlyList<Guid>? EmployeeIds, DateOnly AuthorizationDate, int AuthorizedMinutes, string Reason)
{
    public RaiseOvertimeAuthorizationsCommand ToCommand() =>
        new(EmployeeIds ?? [], AuthorizationDate, AuthorizedMinutes, Reason ?? string.Empty);
}

public sealed record UpdateOvertimeAuthorizationRequest(int AuthorizedMinutes, string Reason)
{
    public UpdateOvertimeAuthorizationCommand ToCommand(Guid publicId) => new(publicId, AuthorizedMinutes, Reason ?? string.Empty);
}

/// <param name="EmployeeId">PublicId of one employee in your scope; omit for everyone you can see.</param>
public sealed record OvertimeAuthorizationListRequest(
    Guid? EmployeeId,
    OvertimeAuthorizationStatus? Status,
    DateOnly? FromDate,
    DateOnly? ToDate,
    int Page = 1,
    int PageSize = ListOvertimeAuthorizationsQuery.DefaultPageSize)
{
    public ListOvertimeAuthorizationsQuery ToQuery() => new(EmployeeId, Status, FromDate, ToDate, Page, PageSize);
}

/// <param name="EmployeeId">PublicId of one employee in your scope; omit for everyone you can see.</param>
/// <param name="ExceedsCap">True for records above a daily or monthly cap.</param>
/// <param name="AwaitingOverride">True for records above a cap that HR hasn't released.</param>
/// <param name="PayrollReady">True for records that may enter the payroll export.</param>
/// <param name="DepartmentId">PublicId of the employees' department.</param>
/// <param name="Search">Part of the employee's code or name.</param>
/// <param name="AwaitingMe">Your approvals inbox: pending OT of your direct reports (HR: also of employees without a manager), oldest first.</param>
/// <param name="Order">Newest (date, newest first) or Attention (cap breaches awaiting HR, then pending, then the rest).</param>
public sealed record OvertimeRecordListRequest(
    Guid? EmployeeId,
    OvertimeRecordStatus? Status,
    DateOnly? FromDate,
    DateOnly? ToDate,
    bool? ExceedsCap,
    bool? AwaitingOverride,
    bool? PayrollReady,
    Guid? DepartmentId,
    string? Search,
    bool AwaitingMe = false,
    OvertimeRecordOrder Order = OvertimeRecordOrder.Newest,
    int Page = 1,
    int PageSize = ListOvertimeRecordsQuery.DefaultPageSize)
{
    public ListOvertimeRecordsQuery ToQuery() =>
        new(EmployeeId, Status, FromDate, ToDate, ExceedsCap, AwaitingOverride, PayrollReady, Page, PageSize, DepartmentId, Search, AwaitingMe, Order);
}

/// <param name="Comment">Optional when approving; required when rejecting.</param>
public sealed record OvertimeDecisionRequest(string? Comment);

/// <param name="Reason">Why this OT may go to payroll above its cap (BR-07); required.</param>
public sealed record OvertimeOverrideRequest(string? Reason);
