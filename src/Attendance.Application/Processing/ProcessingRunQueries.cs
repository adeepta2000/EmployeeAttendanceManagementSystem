using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Organization;
using Attendance.Application.Processing.Abstractions;
using Attendance.Domain.Common;
using Attendance.Domain.Identity;
using Attendance.Domain.Processing;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Processing;

/// <summary>
/// What a manual run with these inputs would do, before it is queued (spec §4.4, step 2): how many employee-days
/// it will calculate, how many it skips and why. It reads only; the same inputs then go to
/// <see cref="QueueAttendanceProcessingCommand"/>.
/// </summary>
public sealed record PreviewAttendanceProcessingQuery(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? DepartmentId = null,
    IReadOnlyList<Guid>? EmployeeIds = null)
    : IQuery<Result<AttendanceProcessingPreviewDto>>;

/// <param name="DateCount">Dates in the range.</param>
/// <param name="EmployeeCount">Employees employed at some point in the range.</param>
/// <param name="EmployeeDays">Employee-dates that will be calculated.</param>
/// <param name="OutsideEmploymentDays">Employee-dates skipped because the employee had not joined yet or had left.</param>
/// <param name="AlreadyProcessed">Of the dates in range, how many already have a processed row; only changed values are rewritten.</param>
/// <param name="LockedDates">Dates in a locked month (FR-10.1): a run over them is refused until HR unlocks the month.</param>
/// <param name="IncludesToday">Today's days stay Pending until their punch window closes.</param>
public sealed record AttendanceProcessingPreviewDto(
    DateOnly FromDate,
    DateOnly ToDate,
    int DateCount,
    int EmployeeCount,
    int EmployeeDays,
    int OutsideEmploymentDays,
    int AlreadyProcessed,
    IReadOnlyList<DateOnly> LockedDates,
    bool IncludesToday);

/// <summary>A manual processing run: the caller's own, or anyone's with company scope.</summary>
public sealed record GetProcessingRunQuery(Guid PublicId) : IQuery<Result<ProcessingRunDto>>;

/// <summary>The newest manual runs first: the caller's own, or everyone's with company scope.</summary>
public sealed record ListProcessingRunsQuery(int Page = 1, int PageSize = ListProcessingRunsQuery.DefaultPageSize)
    : IQuery<PagedResult<ProcessingRunDto>>
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;
}

/// <param name="Department">Set for a department run.</param>
/// <param name="Employee">Set for a run of exactly one employee.</param>
/// <param name="RequestedEmployeeCount">Employees chosen; null for the whole company.</param>
/// <param name="RequestedBy">The requester's employee record; null for an account without one.</param>
/// <param name="IsMine">Whether the caller asked for it.</param>
/// <param name="TotalDays">Employee-days the job will calculate; null until it starts.</param>
public sealed record ProcessingRunDto(
    Guid PublicId,
    DateOnly FromDate,
    DateOnly ToDate,
    ProcessingRunScope Scope,
    OrgUnitRef? Department,
    EmployeeRef? Employee,
    int? RequestedEmployeeCount,
    EmployeeRef? RequestedBy,
    bool IsMine,
    ProcessingRunStatus Status,
    int Attempts,
    DateTime QueuedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    int? TotalEmployees,
    int? TotalDays,
    int EmployeesDone,
    int DaysDone,
    int Created,
    int Updated,
    int Unchanged,
    int Removed,
    int Anomalies,
    int Pending);

internal sealed class PreviewAttendanceProcessingQueryValidator : AbstractValidator<PreviewAttendanceProcessingQuery>
{
    public PreviewAttendanceProcessingQueryValidator()
    {
        Include(new ProcessingRangeRules<PreviewAttendanceProcessingQuery>(q => q.FromDate, q => q.ToDate, q => q.DepartmentId, q => q.EmployeeIds));
    }
}

internal sealed class GetProcessingRunQueryValidator : AbstractValidator<GetProcessingRunQuery>
{
    public GetProcessingRunQueryValidator()
    {
        RuleFor(q => q.PublicId).NotEmpty();
    }
}

internal sealed class ListProcessingRunsQueryValidator : AbstractValidator<ListProcessingRunsQuery>
{
    public ListProcessingRunsQueryValidator()
    {
        RuleFor(q => q.Page).InclusiveBetween(1, 10_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListProcessingRunsQuery.MaxPageSize);
    }
}

internal sealed class PreviewAttendanceProcessingQueryHandler(
    ProcessingTargetResolver targets,
    IAttendanceProcessingRepository repository,
    IAttendancePeriodLocks periodLocks,
    TimeProvider timeProvider)
    : IQueryHandler<PreviewAttendanceProcessingQuery, Result<AttendanceProcessingPreviewDto>>
{
    public async Task<Result<AttendanceProcessingPreviewDto>> HandleAsync(
        PreviewAttendanceProcessingQuery query, CancellationToken cancellationToken)
    {
        var today = BusinessTime.Today(timeProvider.GetUtcNow().UtcDateTime);
        if (query.ToDate > today)
        {
            return ProcessingErrors.FutureDates;
        }

        var resolved = await targets.ResolveAsync(query.DepartmentId, query.EmployeeIds, cancellationToken);
        if (!resolved.IsSuccess)
        {
            return resolved.Error;
        }

        // The same employees the job will find, so the preview's numbers are the run's.
        var employees = await repository.FindEmployeesAsync(resolved.Value.EmployeeIds, query.FromDate, query.ToDate, cancellationToken);
        var dates = query.ToDate.DayNumber - query.FromDate.DayNumber + 1;
        var employeeDays = employees.Sum(e => e.EmployedDays(query.FromDate, query.ToDate));
        var processed = employees.Count == 0
            ? 0
            : await repository.CountDailyAsync([.. employees.Select(e => e.Id)], query.FromDate, query.ToDate, cancellationToken);

        return new AttendanceProcessingPreviewDto(
            query.FromDate,
            query.ToDate,
            dates,
            employees.Count,
            employeeDays,
            (employees.Count * dates) - employeeDays,
            processed,
            LockedDates: await periodLocks.FindLockedDatesAsync(query.FromDate, query.ToDate, cancellationToken),
            IncludesToday: query.ToDate == today);
    }
}

internal sealed class GetProcessingRunQueryHandler(IProcessingRunRepository runs, IUserContextService userContext)
    : IQueryHandler<GetProcessingRunQuery, Result<ProcessingRunDto>>
{
    public async Task<Result<ProcessingRunDto>> HandleAsync(GetProcessingRunQuery query, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        var run = await runs.FindAsync(query.PublicId, ProcessingRunVisibility.RequesterFilter(current), cancellationToken);
        return run is null ? ProcessingErrors.RunNotFound : run.ToDto(current.UserId);
    }
}

internal sealed class ListProcessingRunsQueryHandler(IProcessingRunRepository runs, IUserContextService userContext)
    : IQueryHandler<ListProcessingRunsQuery, PagedResult<ProcessingRunDto>>
{
    public async Task<PagedResult<ProcessingRunDto>> HandleAsync(ListProcessingRunsQuery query, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        var page = await runs.ListAsync(ProcessingRunVisibility.RequesterFilter(current), query.Page, query.PageSize, cancellationToken);
        return page.Map(run => run.ToDto(current.UserId));
    }
}

internal static class ProcessingRunVisibility
{
    /// <summary>
    /// A run's counts describe its scope, so only someone who could see that scope sees it: HR (company scope)
    /// sees every run, anyone else only their own.
    /// </summary>
    public static long? RequesterFilter(UserContext current) =>
        current.Permissions.Contains(Permissions.Scope.Company) ? null : current.UserId;

    /// <remarks>Needs the department, employee and the requester's employee loaded.</remarks>
    public static ProcessingRunDto ToDto(this ProcessingRun run, long currentUserId) => new(
        run.PublicId,
        run.FromDate,
        run.ToDate,
        run.Scope,
        run.Department is { } department ? new OrgUnitRef(department.PublicId, department.Code, department.Name) : null,
        run.Employee is { } employee ? new EmployeeRef(employee.PublicId, employee.EmployeeCode, employee.FullName) : null,
        run.RequestedEmployeeCount,
        run.RequestedByUser?.Employee is { } requester ? new EmployeeRef(requester.PublicId, requester.EmployeeCode, requester.FullName) : null,
        run.RequestedByUserId == currentUserId,
        run.Status,
        run.Attempts,
        run.QueuedAtUtc,
        run.StartedAtUtc,
        run.FinishedAtUtc,
        run.TotalEmployees,
        run.TotalDays,
        run.EmployeesDone,
        run.DaysDone,
        run.Created,
        run.Updated,
        run.Unchanged,
        run.Removed,
        run.Anomalies,
        run.Pending);
}
