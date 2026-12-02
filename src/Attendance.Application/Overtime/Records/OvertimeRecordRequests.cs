using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Overtime.Abstractions;
using Attendance.Application.Overtime.Authorizations;
using Attendance.Application.Scheduling;
using Attendance.Domain.Identity;
using Attendance.Domain.Organization;
using Attendance.Domain.Overtime;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Overtime.Records;

// Attendance processing writes the records; people only decide them. The employee's manager (overtime.approve,
// the employee in scope) approves or rejects a pending record (FR-5.6); HR (overtime.override) releases one above
// a cap for payroll with a reason (BR-07). Nobody decides or releases their own OT (BR-09), checked first. Nothing
// changes in a locked month (FR-10.1).

public sealed record GetOvertimeRecordQuery(Guid PublicId) : IQuery<Result<OvertimeRecordDto>>;

/// <summary>A page of the live OT records in the caller's scope (FR-8.3), newest date first then employee code.</summary>
/// <param name="EmployeeId">PublicId of one employee; one outside the caller's scope never matches.</param>
/// <param name="ExceedsCap">True for records above the daily or monthly cap, false for those within both.</param>
/// <param name="AwaitingOverride">True for records above a cap that HR hasn't released yet (and aren't rejected).</param>
/// <param name="PayrollReady">True for records that may enter the payroll export, false for those that may not.</param>
/// <param name="DepartmentId">PublicId of the employees' department (its own employees, not sub-departments).</param>
/// <param name="Search">Part of the employee's code or name.</param>
/// <param name="AwaitingMe">
/// True for the caller's approvals inbox (screen 14), oldest date first; see <see cref="OvertimeInbox"/>. Empty
/// without <c>overtime.approve</c> or an employee record.
/// </param>
/// <param name="Order">How the page is sorted; ignored for the inbox.</param>
public sealed record ListOvertimeRecordsQuery(
    Guid? EmployeeId = null,
    OvertimeRecordStatus? Status = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    bool? ExceedsCap = null,
    bool? AwaitingOverride = null,
    bool? PayrollReady = null,
    int Page = 1,
    int PageSize = ListOvertimeRecordsQuery.DefaultPageSize,
    Guid? DepartmentId = null,
    string? Search = null,
    bool AwaitingMe = false,
    OvertimeRecordOrder Order = OvertimeRecordOrder.Newest)
    : IQuery<PagedResult<OvertimeRecordDto>>
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxPage = 100_000;
    public const int SearchMaxLength = 100;
}

/// <summary>How a list of OT records is sorted.</summary>
public enum OvertimeRecordOrder
{
    /// <summary>Newest date first, then employee code.</summary>
    Newest = 0,

    /// <summary>
    /// What needs a decision first (screen 23): records above a cap that HR hasn't released, then pending ones,
    /// then the rest; within each, oldest date first, then employee code.
    /// </summary>
    Attention = 1,
}

/// <summary>
/// What an approver can decide now (screen 14's Overtime tab), never their own OT (BR-09): pending records of
/// their direct reports (FR-5.6: the manager approves); with company scope (HR), also pending records of
/// employees without an active reporting manager. HR's cap releases are screen 23's, not the inbox's.
/// </summary>
public sealed record OvertimeInbox(long ApproverEmployeeId, bool CompanyScope);

public sealed record ApproveOvertimeRecordCommand(Guid PublicId, string? Comment) : ICommand<Result<OvertimeRecordDto>>;

public sealed record RejectOvertimeRecordCommand(Guid PublicId, string Comment) : ICommand<Result<OvertimeRecordDto>>;

/// <summary>HR releases a cap-exceeding record for the payroll export, saying why (BR-07).</summary>
public sealed record OverrideOvertimeCapCommand(Guid PublicId, string Reason) : ICommand<Result<OvertimeRecordDto>>;

internal sealed class ListOvertimeRecordsQueryValidator : AbstractValidator<ListOvertimeRecordsQuery>
{
    public ListOvertimeRecordsQueryValidator()
    {
        RuleFor(q => q.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(q => q.Status).IsInEnum();
        RuleFor(q => q.FromDate!.Value).MustBeScheduleDate().When(q => q.FromDate.HasValue).OverridePropertyName(nameof(ListOvertimeRecordsQuery.FromDate));
        RuleFor(q => q.ToDate!.Value).MustBeScheduleDate().When(q => q.ToDate.HasValue).OverridePropertyName(nameof(ListOvertimeRecordsQuery.ToDate));
        RuleFor(q => q.ToDate)
            .GreaterThanOrEqualTo(q => q.FromDate)
            .When(q => q.FromDate.HasValue && q.ToDate.HasValue)
            .WithMessage("'To Date' must be on or after the start date.");
        RuleFor(q => q.Page).InclusiveBetween(1, ListOvertimeRecordsQuery.MaxPage);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListOvertimeRecordsQuery.MaxPageSize);
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        RuleFor(q => q.Search).MaximumLength(ListOvertimeRecordsQuery.SearchMaxLength);
        RuleFor(q => q.Order).IsInEnum();
    }
}

internal sealed class ApproveOvertimeRecordCommandValidator : AbstractValidator<ApproveOvertimeRecordCommand>
{
    public ApproveOvertimeRecordCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Comment).MaximumLength(OvertimeRecord.CommentMaxLength);
    }
}

internal sealed class RejectOvertimeRecordCommandValidator : AbstractValidator<RejectOvertimeRecordCommand>
{
    public RejectOvertimeRecordCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Comment)
            .Must(c => !string.IsNullOrWhiteSpace(c))
            .WithMessage("Say why the overtime is rejected.")
            .MaximumLength(OvertimeRecord.CommentMaxLength);
    }
}

internal sealed class OverrideOvertimeCapCommandValidator : AbstractValidator<OverrideOvertimeCapCommand>
{
    public OverrideOvertimeCapCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Reason)
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithMessage("Say why this overtime may go to payroll above its cap.")
            .MaximumLength(OvertimeRecord.OverrideReasonMaxLength);
    }
}

internal sealed class GetOvertimeRecordQueryHandler(IOvertimeRecordRepository records, EmployeeScopeResolver scopes)
    : IQueryHandler<GetOvertimeRecordQuery, Result<OvertimeRecordDto>>
{
    public async Task<Result<OvertimeRecordDto>> HandleAsync(GetOvertimeRecordQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return await records.FindAsync(query.PublicId, scope, cancellationToken) is { } record
            ? record.ToDto()
            : OvertimeRecordErrors.NotFound;
    }
}

internal sealed class ListOvertimeRecordsQueryHandler(
    IOvertimeRecordRepository records,
    EmployeeScopeResolver scopes,
    IUserContextService userContext)
    : IQueryHandler<ListOvertimeRecordsQuery, PagedResult<OvertimeRecordDto>>
{
    public async Task<PagedResult<OvertimeRecordDto>> HandleAsync(ListOvertimeRecordsQuery query, CancellationToken cancellationToken)
    {
        OvertimeInbox? inbox = null;
        if (query.AwaitingMe)
        {
            var current = await userContext.GetCurrentAsync(cancellationToken);
            if (current.EmployeeId is not { } approverId || !current.HasPermission(Permissions.Overtime.Approve))
            {
                return new PagedResult<OvertimeRecordDto>([], query.Page, query.PageSize, 0);
            }

            inbox = new OvertimeInbox(approverId, current.HasPermission(Permissions.Scope.Company));
        }

        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return (await records.ListAsync(query, scope, inbox, cancellationToken)).Map(r => r.ToDto());
    }
}

internal sealed class ApproveOvertimeRecordCommandHandler(
    OvertimeDecisionService decisions,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<ApproveOvertimeRecordCommand, Result<OvertimeRecordDto>>
{
    public async Task<Result<OvertimeRecordDto>> HandleAsync(ApproveOvertimeRecordCommand command, CancellationToken cancellationToken)
    {
        var found = await decisions.FindToDecideAsync(command.PublicId, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (record, approver) = found.Value;
        record.Approve(approver, timeProvider.GetUtcNow().UtcDateTime, command.Comment);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return record.ToDto();
    }
}

internal sealed class RejectOvertimeRecordCommandHandler(
    OvertimeDecisionService decisions,
    IOvertimeRecordRepository records,
    IOvertimeRuleRepository rules,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<RejectOvertimeRecordCommand, Result<OvertimeRecordDto>>
{
    public async Task<Result<OvertimeRecordDto>> HandleAsync(RejectOvertimeRecordCommand command, CancellationToken cancellationToken)
    {
        var found = await decisions.FindToDecideAsync(command.PublicId, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (record, approver) = found.Value;
        record.Reject(approver, timeProvider.GetUtcNow().UtcDateTime, command.Comment);

        // Rejected OT isn't paid, so it stops counting towards the monthly cap: the month's later days may fall
        // back under it.
        var month = await records.ListMonthAsync(record.EmployeeId, record.AttendanceDate.Year, record.AttendanceDate.Month, cancellationToken);
        var book = new OvertimeRuleBook(await rules.ListAllAsync(cancellationToken));
        OvertimeMonthlyCap.Apply(month, ruleId => book.FindById(ruleId)?.MonthlyCapMinutes);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return record.ToDto();
    }
}

internal sealed class OverrideOvertimeCapCommandHandler(
    IOvertimeRecordRepository records,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<OverrideOvertimeCapCommand, Result<OvertimeRecordDto>>
{
    public async Task<Result<OvertimeRecordDto>> HandleAsync(OverrideOvertimeCapCommand command, CancellationToken cancellationToken)
    {
        var found = await OvertimeDecisionService.FindForCallerAsync(
            command.PublicId, records, userContext, scopes, periodLocks, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (record, hr) = found.Value;
        if (record.Status == OvertimeRecordStatus.Rejected)
        {
            return OvertimeRecordErrors.Rejected;
        }

        if (!record.ExceedsCap)
        {
            return OvertimeRecordErrors.CapNotExceeded;
        }

        if (record.IsCapOverridden)
        {
            return OvertimeRecordErrors.AlreadyOverridden;
        }

        record.OverrideCap(hr, timeProvider.GetUtcNow().UtcDateTime, command.Reason);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return record.ToDto();
    }
}

/// <summary>Finds a record the caller may act on, with the checks shared by approval, rejection and the cap override.</summary>
internal sealed class OvertimeDecisionService(
    IOvertimeRecordRepository records,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks)
{
    /// <summary>A pending record and the caller as approver; see <see cref="FindForCallerAsync"/> for the other refusals.</summary>
    public async Task<Result<(OvertimeRecord Record, Employee Approver)>> FindToDecideAsync(Guid publicId, CancellationToken cancellationToken)
    {
        var found = await FindForCallerAsync(publicId, records, userContext, scopes, periodLocks, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        return found.Value.Record.Status == OvertimeRecordStatus.Pending
            ? found.Value
            : OvertimeRecordErrors.NotPending(found.Value.Record.Status);
    }

    /// <summary>
    /// The record and the caller: NotFound outside the caller's scope; Forbidden without an employee record or for
    /// the caller's own OT (BR-09, before anything else about the record); Conflict in a locked month (FR-10.1).
    /// </summary>
    public static async Task<Result<(OvertimeRecord Record, Employee Approver)>> FindForCallerAsync(
        Guid publicId,
        IOvertimeRecordRepository records,
        IUserContextService userContext,
        EmployeeScopeResolver scopes,
        IAttendancePeriodLocks periodLocks,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var record = await records.FindAsync(publicId, scope, cancellationToken);
        if (record is null)
        {
            return OvertimeRecordErrors.NotFound;
        }

        var approver = await OvertimeAccess.FindCallerEmployeeAsync(userContext, records, cancellationToken);
        if (approver is null)
        {
            return OvertimeRecordErrors.NoEmployeeRecord;
        }

        if (record.IsFor(approver.Id))
        {
            return OvertimeRecordErrors.SelfApproval;
        }

        var locked = await periodLocks.FindLockedDatesAsync(record.AttendanceDate, record.AttendanceDate, cancellationToken);
        return locked.Count > 0 ? OvertimeRecordErrors.PeriodLocked(record.AttendanceDate) : (record, approver);
    }
}
