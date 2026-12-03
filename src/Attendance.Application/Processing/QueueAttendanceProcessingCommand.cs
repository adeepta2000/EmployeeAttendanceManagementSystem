using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Periods;
using Attendance.Application.Processing.Abstractions;
using Attendance.Application.Scheduling;
using Attendance.Domain.Common;
using Attendance.Domain.Processing;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Processing;

/// <summary>
/// HR runs processing by hand for any date range up to today (FR-4.4), for the whole company, a department or
/// chosen employees, all inside the caller's scope (FR-8.3). The run is queued as a background job; this
/// returns as soon as it is queued. A range touching a locked month is refused (FR-10.1): the run would have to
/// skip those dates, and HR asked for them. The job itself skips locked dates too, for runs queued otherwise.
/// </summary>
/// <param name="DepartmentId">PublicId of a department: only its employees, active or not.</param>
/// <param name="EmployeeIds">PublicIds of the employees to process, active or not; at most <see cref="MaxEmployees"/>.</param>
public sealed record QueueAttendanceProcessingCommand(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? DepartmentId = null,
    IReadOnlyList<Guid>? EmployeeIds = null)
    : ICommand<Result<AttendanceProcessingQueuedDto>>
{
    public const int MaxEmployees = 100;
}

/// <param name="RunId">PublicId of the run: poll <c>GET api/attendance/processing/runs/{RunId}</c> for its progress.</param>
/// <param name="JobId">The background job's ID.</param>
/// <param name="EmployeeCount">Employees the run covers; null for every employee of the company.</param>
public sealed record AttendanceProcessingQueuedDto(Guid RunId, string JobId, DateOnly FromDate, DateOnly ToDate, int? EmployeeCount);

public static class ProcessingErrors
{
    public static readonly Error FutureDates = new(
        "processing.future_dates", "Attendance can be processed up to today, not for future dates.", ErrorType.Validation);

    /// <summary>Also returned for an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error EmployeeNotFound = new(
        "processing.employee_not_found", "An employee was not found.", ErrorType.Validation);

    public static readonly Error DepartmentNotFound = new(
        "processing.department_not_found", "The department was not found.", ErrorType.Validation);

    /// <summary>Also returned for someone else's run without company scope.</summary>
    public static readonly Error RunNotFound = new(
        "processing.run_not_found", "The processing run was not found.", ErrorType.NotFound);
}

internal sealed class QueueAttendanceProcessingCommandValidator : AbstractValidator<QueueAttendanceProcessingCommand>
{
    public QueueAttendanceProcessingCommandValidator()
    {
        Include(new ProcessingRangeRules<QueueAttendanceProcessingCommand>(c => c.FromDate, c => c.ToDate, c => c.DepartmentId, c => c.EmployeeIds));
    }
}

/// <summary>The range and filter rules shared by the run and its preview.</summary>
internal sealed class ProcessingRangeRules<T> : AbstractValidator<T>
{
    public ProcessingRangeRules(
        System.Linq.Expressions.Expression<Func<T, DateOnly>> from,
        System.Linq.Expressions.Expression<Func<T, DateOnly>> to,
        System.Linq.Expressions.Expression<Func<T, Guid?>> departmentId,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<Guid>?>> employeeIds)
    {
        var getFrom = from.Compile();
        var getDepartment = departmentId.Compile();
        var getEmployees = employeeIds.Compile();

        RuleFor(from).MustBeScheduleDate();
        RuleFor(to).MustBeScheduleDate().MustEndWithinRange(getFrom);
        RuleFor(departmentId).NotEqual(Guid.Empty);
        RuleFor(employeeIds)
            .Must(ids => ids is { Count: > 0 and <= QueueAttendanceProcessingCommand.MaxEmployees })
            .When(c => getEmployees(c) is not null)
            .WithMessage($"Choose between 1 and {QueueAttendanceProcessingCommand.MaxEmployees} employees.");
        RuleFor(c => c)
            .Must(c => getDepartment(c) is null || getEmployees(c) is null)
            .WithName("employeeIds")
            .WithMessage("Choose a department or employees, not both.");
    }
}

/// <summary>Who a manual run covers, resolved inside the caller's scope (FR-8.3).</summary>
/// <param name="EmployeeIds">Internal IDs; null for every employee of the company.</param>
internal sealed record ProcessingTarget(
    IReadOnlyList<long>? EmployeeIds, ProcessingRunScope Scope, long? DepartmentId, long? SingleEmployeeId);

internal sealed class ProcessingTargetResolver(IAttendanceProcessingRepository repository, EmployeeScopeResolver scopes)
{
    public async Task<Result<ProcessingTarget>> ResolveAsync(
        Guid? departmentId, IReadOnlyList<Guid>? employeeIds, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);

        if (employeeIds is { } publicIds)
        {
            var ids = await repository.ResolveEmployeeIdsAsync([.. publicIds.Distinct()], scope, cancellationToken);
            return ids is null
                ? ProcessingErrors.EmployeeNotFound
                : new ProcessingTarget(ids, ProcessingRunScope.Employees, null, ids.Count == 1 ? ids[0] : null);
        }

        if (departmentId is { } department)
        {
            var found = await repository.FindDepartmentEmployeeIdsAsync(department, scope, cancellationToken);
            return found is null
                ? ProcessingErrors.DepartmentNotFound
                : new ProcessingTarget(found.EmployeeIds, ProcessingRunScope.Department, found.DepartmentId, null);
        }

        return new ProcessingTarget(scope.IsCompanyWide ? null : [.. scope.EmployeeIds], ProcessingRunScope.Everyone, null, null);
    }
}

internal sealed class QueueAttendanceProcessingCommandHandler(
    ProcessingTargetResolver targets,
    IProcessingRunRepository runs,
    IAttendanceProcessingQueue queue,
    IAttendancePeriodLocks periodLocks,
    IUserContextService userContext,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<QueueAttendanceProcessingCommand, Result<AttendanceProcessingQueuedDto>>
{
    public async Task<Result<AttendanceProcessingQueuedDto>> HandleAsync(
        QueueAttendanceProcessingCommand command, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (command.ToDate > BusinessTime.Today(nowUtc))
        {
            return ProcessingErrors.FutureDates;
        }

        if (await periodLocks.CheckUnlockedAsync(command.FromDate, command.ToDate, "processing", cancellationToken) is { } locked)
        {
            return locked;
        }

        var resolved = await targets.ResolveAsync(command.DepartmentId, command.EmployeeIds, cancellationToken);
        if (!resolved.IsSuccess)
        {
            return resolved.Error;
        }

        var target = resolved.Value;
        var current = await userContext.GetCurrentAsync(cancellationToken);

        // The run is stored before the job is queued, so the job always finds it.
        var run = ProcessingRun.Queue(
            command.FromDate,
            command.ToDate,
            target.Scope,
            target.DepartmentId,
            target.SingleEmployeeId,
            target.EmployeeIds?.Count,
            current.UserId,
            nowUtc);
        runs.Add(run);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        string jobId;
        try
        {
            jobId = queue.Enqueue(new AttendanceProcessingRequest(
                command.FromDate, command.ToDate, target.EmployeeIds, current.UserPublicId.ToString(), "Manual", run.Id));
        }
        catch
        {
            run.Fail(timeProvider.GetUtcNow().UtcDateTime);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            throw;
        }

        run.AssignJob(jobId);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new AttendanceProcessingQueuedDto(run.PublicId, jobId, command.FromDate, command.ToDate, target.EmployeeIds?.Count);
    }
}
