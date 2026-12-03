using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Organization.Abstractions;
using Attendance.Application.Overtime.Abstractions;
using Attendance.Application.Periods;
using Attendance.Application.Scheduling;
using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using Attendance.Domain.Overtime;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Overtime.Authorizations;

// A manager with overtime.authorize raises an authorization for an employee in their scope, before the day
// (FR-5.5): today or later. Never for themselves (BR-09). It counts only where the employee's OT rule for the day
// is in pre-approved mode. Each change raises AttendanceRecalculationRequested for the date. A date in a locked month
// is refused (FR-10.1); since only a month that has ended can be locked, that is a safety net here.

/// <param name="EmployeeId">PublicId of an active employee in the caller's scope.</param>
/// <param name="AuthorizationDate">Today or later, in Asia/Dhaka.</param>
public sealed record RaiseOvertimeAuthorizationCommand(Guid EmployeeId, DateOnly AuthorizationDate, int AuthorizedMinutes, string Reason)
    : ICommand<Result<OvertimeAuthorizationDto>>
{
    public override string ToString() =>
        $"RaiseOvertimeAuthorizationCommand({EmployeeId}, {AuthorizationDate:yyyy-MM-dd}, {AuthorizedMinutes} min)";
}

/// <summary>
/// Screen 17: the same authorization (date, minutes, reason) for several employees at once, all or nothing.
/// Every check of <see cref="RaiseOvertimeAuthorizationCommand"/> applies to each employee; the first one that
/// fails refuses the whole request and names who it is about.
/// </summary>
/// <param name="EmployeeIds">PublicIds of 1 to <see cref="MaxEmployees"/> active employees in the caller's scope.</param>
public sealed record RaiseOvertimeAuthorizationsCommand(
    IReadOnlyList<Guid> EmployeeIds, DateOnly AuthorizationDate, int AuthorizedMinutes, string Reason)
    : ICommand<Result<IReadOnlyList<OvertimeAuthorizationDto>>>
{
    public const int MaxEmployees = 100;

    public override string ToString() =>
        $"RaiseOvertimeAuthorizationsCommand({EmployeeIds.Count} employees, {AuthorizationDate:yyyy-MM-dd}, {AuthorizedMinutes} min)";
}

public sealed record UpdateOvertimeAuthorizationCommand(Guid PublicId, int AuthorizedMinutes, string Reason)
    : ICommand<Result<OvertimeAuthorizationDto>>
{
    public override string ToString() => $"UpdateOvertimeAuthorizationCommand({PublicId}, {AuthorizedMinutes} min)";
}

public sealed record CancelOvertimeAuthorizationCommand(Guid PublicId) : ICommand<Result<OvertimeAuthorizationDto>>;

public sealed record GetOvertimeAuthorizationQuery(Guid PublicId) : IQuery<Result<OvertimeAuthorizationDto>>;

/// <summary>A page of the authorizations in the caller's scope (FR-8.3), newest date first.</summary>
/// <param name="EmployeeId">PublicId of one employee; one outside the caller's scope never matches.</param>
public sealed record ListOvertimeAuthorizationsQuery(
    Guid? EmployeeId = null,
    OvertimeAuthorizationStatus? Status = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = ListOvertimeAuthorizationsQuery.DefaultPageSize)
    : IQuery<PagedResult<OvertimeAuthorizationDto>>
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxPage = 100_000;
}

internal sealed class RaiseOvertimeAuthorizationCommandValidator : AbstractValidator<RaiseOvertimeAuthorizationCommand>
{
    public RaiseOvertimeAuthorizationCommandValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.AuthorizationDate).MustBeScheduleDate();
        RuleFor(c => c.AuthorizedMinutes).InclusiveBetween(1, OvertimeAuthorization.MaxMinutes);
        RuleFor(c => c.Reason).NotEmpty().Must(r => r.Trim().Length > 0).MaximumLength(OvertimeAuthorization.ReasonMaxLength);
    }
}

internal sealed class RaiseOvertimeAuthorizationsCommandValidator : AbstractValidator<RaiseOvertimeAuthorizationsCommand>
{
    public RaiseOvertimeAuthorizationsCommandValidator()
    {
        RuleFor(c => c.EmployeeIds)
            .NotEmpty()
            .WithMessage("Choose at least one employee.")
            .Must(ids => ids.Count <= RaiseOvertimeAuthorizationsCommand.MaxEmployees)
            .WithMessage($"Choose at most {RaiseOvertimeAuthorizationsCommand.MaxEmployees} employees at a time.")
            .Must(ids => ids.Distinct().Count() == ids.Count)
            .WithMessage("Each employee may be listed once.");
        RuleForEach(c => c.EmployeeIds).NotEmpty();
        RuleFor(c => c.AuthorizationDate).MustBeScheduleDate();
        RuleFor(c => c.AuthorizedMinutes).InclusiveBetween(1, OvertimeAuthorization.MaxMinutes);
        RuleFor(c => c.Reason).NotEmpty().Must(r => r.Trim().Length > 0).MaximumLength(OvertimeAuthorization.ReasonMaxLength);
    }
}

internal sealed class UpdateOvertimeAuthorizationCommandValidator : AbstractValidator<UpdateOvertimeAuthorizationCommand>
{
    public UpdateOvertimeAuthorizationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.AuthorizedMinutes).InclusiveBetween(1, OvertimeAuthorization.MaxMinutes);
        RuleFor(c => c.Reason).NotEmpty().Must(r => r.Trim().Length > 0).MaximumLength(OvertimeAuthorization.ReasonMaxLength);
    }
}

internal sealed class CancelOvertimeAuthorizationCommandValidator : AbstractValidator<CancelOvertimeAuthorizationCommand>
{
    public CancelOvertimeAuthorizationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
    }
}

internal sealed class ListOvertimeAuthorizationsQueryValidator : AbstractValidator<ListOvertimeAuthorizationsQuery>
{
    public ListOvertimeAuthorizationsQueryValidator()
    {
        RuleFor(q => q.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(q => q.Status).IsInEnum();
        RuleFor(q => q.FromDate!.Value).MustBeScheduleDate().When(q => q.FromDate.HasValue).OverridePropertyName(nameof(ListOvertimeAuthorizationsQuery.FromDate));
        RuleFor(q => q.ToDate!.Value).MustBeScheduleDate().When(q => q.ToDate.HasValue).OverridePropertyName(nameof(ListOvertimeAuthorizationsQuery.ToDate));
        RuleFor(q => q.ToDate)
            .GreaterThanOrEqualTo(q => q.FromDate)
            .When(q => q.FromDate.HasValue && q.ToDate.HasValue)
            .WithMessage("'To Date' must be on or after the start date.");
        RuleFor(q => q.Page).InclusiveBetween(1, ListOvertimeAuthorizationsQuery.MaxPage);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListOvertimeAuthorizationsQuery.MaxPageSize);
    }
}

internal sealed class RaiseOvertimeAuthorizationCommandHandler(
    IOvertimeAuthorizationRepository authorizations,
    IOvertimeRecordRepository records,
    IEmployeeRepository employees,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<RaiseOvertimeAuthorizationCommand, Result<OvertimeAuthorizationDto>>
{
    public async Task<Result<OvertimeAuthorizationDto>> HandleAsync(RaiseOvertimeAuthorizationCommand command, CancellationToken cancellationToken)
    {
        var manager = await OvertimeAccess.FindCallerEmployeeAsync(userContext, records, cancellationToken);
        if (manager is not { IsActive: true })
        {
            return OvertimeAuthorizationErrors.NoEmployeeRecord;
        }

        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var employee = await employees.FindAsync(command.EmployeeId, scope, cancellationToken);
        if (employee is not { IsActive: true })
        {
            return OvertimeAuthorizationErrors.EmployeeNotFound;
        }

        // BR-09 before anything else about the request.
        if (employee.Id == manager.Id)
        {
            return OvertimeAuthorizationErrors.SelfAuthorization;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (command.AuthorizationDate < BusinessTime.Today(nowUtc))
        {
            return OvertimeAuthorizationErrors.PastDate;
        }

        if (command.AuthorizationDate < employee.JoiningDate)
        {
            return OvertimeAuthorizationErrors.BeforeJoining;
        }

        if (await periodLocks.CheckUnlockedAsync(command.AuthorizationDate, OvertimeAccess.AuthorizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        if (await authorizations.AuthorizedExistsAsync(employee.Id, command.AuthorizationDate, cancellationToken))
        {
            return OvertimeAuthorizationErrors.Exists(command.AuthorizationDate);
        }

        var authorization = OvertimeAuthorization.Raise(
            employee, manager, command.AuthorizationDate, command.AuthorizedMinutes, command.Reason, nowUtc, BusinessTime.Today(nowUtc));
        authorizations.Add(authorization);

        // The filtered unique index catches a concurrent duplicate; it surfaces as a 409 like the check above.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return authorization.ToDto();
    }
}

internal sealed class RaiseOvertimeAuthorizationsCommandHandler(
    IOvertimeAuthorizationRepository authorizations,
    IOvertimeRecordRepository records,
    IEmployeeRepository employees,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<RaiseOvertimeAuthorizationsCommand, Result<IReadOnlyList<OvertimeAuthorizationDto>>>
{
    public async Task<Result<IReadOnlyList<OvertimeAuthorizationDto>>> HandleAsync(
        RaiseOvertimeAuthorizationsCommand command, CancellationToken cancellationToken)
    {
        var manager = await OvertimeAccess.FindCallerEmployeeAsync(userContext, records, cancellationToken);
        if (manager is not { IsActive: true })
        {
            return OvertimeAuthorizationErrors.NoEmployeeRecord;
        }

        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var found = new List<Employee>(command.EmployeeIds.Count);
        foreach (var employeeId in command.EmployeeIds)
        {
            var employee = await employees.FindAsync(employeeId, scope, cancellationToken);
            if (employee is not { IsActive: true })
            {
                return OvertimeAuthorizationErrors.EmployeeNotFound;
            }

            found.Add(employee);
        }

        // BR-09 before anything else about the request.
        if (found.Any(e => e.Id == manager.Id))
        {
            return OvertimeAuthorizationErrors.SelfAuthorization;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var today = BusinessTime.Today(nowUtc);
        if (command.AuthorizationDate < today)
        {
            return OvertimeAuthorizationErrors.PastDate;
        }

        if (found.FirstOrDefault(e => command.AuthorizationDate < e.JoiningDate) is { } notJoined)
        {
            return OvertimeAuthorizationErrors.BeforeJoiningFor(notJoined);
        }

        if (await periodLocks.CheckUnlockedAsync(command.AuthorizationDate, OvertimeAccess.AuthorizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        var existing = new List<Employee>();
        foreach (var employee in found)
        {
            if (await authorizations.AuthorizedExistsAsync(employee.Id, command.AuthorizationDate, cancellationToken))
            {
                existing.Add(employee);
            }
        }

        if (existing.Count > 0)
        {
            return OvertimeAuthorizationErrors.ExistsFor(command.AuthorizationDate, existing);
        }

        var raised = found
            .Select(employee => OvertimeAuthorization.Raise(
                employee, manager, command.AuthorizationDate, command.AuthorizedMinutes, command.Reason, nowUtc, today))
            .ToList();
        foreach (var authorization in raised)
        {
            authorizations.Add(authorization);
        }

        // One save, so all or none; the filtered unique index catches a concurrent duplicate as a 409.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<IReadOnlyList<OvertimeAuthorizationDto>>.Success([.. raised.Select(a => a.ToDto())]);
    }
}

internal sealed class UpdateOvertimeAuthorizationCommandHandler(
    IOvertimeAuthorizationRepository authorizations,
    IOvertimeRecordRepository records,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<UpdateOvertimeAuthorizationCommand, Result<OvertimeAuthorizationDto>>
{
    public async Task<Result<OvertimeAuthorizationDto>> HandleAsync(UpdateOvertimeAuthorizationCommand command, CancellationToken cancellationToken)
    {
        var found = await OvertimeAccess.FindChangeableAuthorizationAsync(
            command.PublicId, authorizations, records, userContext, scopes, timeProvider, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (authorization, _, today) = found.Value;
        if (await periodLocks.CheckUnlockedAsync(authorization.AuthorizationDate, OvertimeAccess.AuthorizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        authorization.Update(command.AuthorizedMinutes, command.Reason, today);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return authorization.ToDto();
    }
}

internal sealed class CancelOvertimeAuthorizationCommandHandler(
    IOvertimeAuthorizationRepository authorizations,
    IOvertimeRecordRepository records,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<CancelOvertimeAuthorizationCommand, Result<OvertimeAuthorizationDto>>
{
    public async Task<Result<OvertimeAuthorizationDto>> HandleAsync(CancelOvertimeAuthorizationCommand command, CancellationToken cancellationToken)
    {
        var found = await OvertimeAccess.FindChangeableAuthorizationAsync(
            command.PublicId, authorizations, records, userContext, scopes, timeProvider, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (authorization, manager, today) = found.Value;
        if (await periodLocks.CheckUnlockedAsync(authorization.AuthorizationDate, OvertimeAccess.AuthorizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        authorization.Cancel(manager, timeProvider.GetUtcNow().UtcDateTime, today);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return authorization.ToDto();
    }
}

internal sealed class GetOvertimeAuthorizationQueryHandler(IOvertimeAuthorizationRepository authorizations, EmployeeScopeResolver scopes)
    : IQueryHandler<GetOvertimeAuthorizationQuery, Result<OvertimeAuthorizationDto>>
{
    public async Task<Result<OvertimeAuthorizationDto>> HandleAsync(GetOvertimeAuthorizationQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return await authorizations.FindAsync(query.PublicId, scope, cancellationToken) is { } authorization
            ? authorization.ToDto()
            : OvertimeAuthorizationErrors.NotFound;
    }
}

internal sealed class ListOvertimeAuthorizationsQueryHandler(IOvertimeAuthorizationRepository authorizations, EmployeeScopeResolver scopes)
    : IQueryHandler<ListOvertimeAuthorizationsQuery, PagedResult<OvertimeAuthorizationDto>>
{
    public async Task<PagedResult<OvertimeAuthorizationDto>> HandleAsync(ListOvertimeAuthorizationsQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return (await authorizations.ListAsync(query, scope, cancellationToken)).Map(a => a.ToDto());
    }
}

internal static class OvertimeAccess
{
    /// <summary>For the period-lock refusal (FR-10.1).</summary>
    public const string AuthorizationSubject = "an OT authorization";

    /// <summary>The caller's own employee record, or null for an account without one.</summary>
    public static async Task<Employee?> FindCallerEmployeeAsync(
        IUserContextService userContext, IOvertimeRecordRepository records, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        return current.EmployeeId is { } employeeId ? await records.FindEmployeeAsync(employeeId, cancellationToken) : null;
    }

    /// <summary>
    /// An authorization the caller may change or cancel now, the caller, and today: NotFound outside their scope,
    /// Forbidden for their own OT (BR-09) or without an employee record, Conflict once cancelled or past.
    /// </summary>
    public static async Task<Result<(OvertimeAuthorization Authorization, Employee Manager, DateOnly Today)>> FindChangeableAuthorizationAsync(
        Guid publicId,
        IOvertimeAuthorizationRepository authorizations,
        IOvertimeRecordRepository records,
        IUserContextService userContext,
        EmployeeScopeResolver scopes,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var authorization = await authorizations.FindAsync(publicId, scope, cancellationToken);
        if (authorization is null)
        {
            return OvertimeAuthorizationErrors.NotFound;
        }

        var manager = await FindCallerEmployeeAsync(userContext, records, cancellationToken);
        if (manager is null)
        {
            return OvertimeAuthorizationErrors.NoEmployeeRecord;
        }

        if (authorization.IsFor(manager.Id))
        {
            return OvertimeAuthorizationErrors.SelfAuthorization;
        }

        var today = BusinessTime.Today(timeProvider.GetUtcNow().UtcDateTime);
        return authorization.IsAuthorized && authorization.AuthorizationDate >= today
            ? (authorization, manager, today)
            : OvertimeAuthorizationErrors.NotChangeable(authorization);
    }
}
