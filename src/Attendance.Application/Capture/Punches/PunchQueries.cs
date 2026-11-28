using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Scheduling;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Capture.Punches;

/// <summary>One raw punch, if its employee is in the caller's scope (FR-8.3); NotFound otherwise.</summary>
public sealed record GetPunchQuery(Guid PublicId) : IQuery<Result<PunchDto>>;

/// <summary>
/// A page of the raw punches in the caller's scope whose Asia/Dhaka date is between
/// <see cref="FromDate"/> and <see cref="ToDate"/> (at most <see cref="ScheduleLimits.MaxRangeDays"/> days),
/// by local time and then employee code. An employee sees their own, a manager their reporting tree, HR
/// everyone (FR-8.3).
/// </summary>
/// <param name="EmployeeId">PublicId of one employee; one outside the caller's scope never matches.</param>
public sealed record ListPunchesQuery(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? EmployeeId = null,
    int Page = 1,
    int PageSize = ListPunchesQuery.DefaultPageSize)
    : IQuery<PagedResult<PunchDto>>
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 500;
    public const int MaxPage = 100_000;
}

internal sealed class ListPunchesQueryValidator : AbstractValidator<ListPunchesQuery>
{
    public ListPunchesQueryValidator()
    {
        RuleFor(q => q.FromDate).MustBeScheduleDate();
        RuleFor(q => q.ToDate).MustBeScheduleDate().MustEndWithinRange(q => q.FromDate);
        RuleFor(q => q.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(q => q.Page).InclusiveBetween(1, ListPunchesQuery.MaxPage);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListPunchesQuery.MaxPageSize);
    }
}

internal sealed class GetPunchQueryHandler(IPunchLogRepository punches, EmployeeScopeResolver scopes)
    : IQueryHandler<GetPunchQuery, Result<PunchDto>>
{
    public async Task<Result<PunchDto>> HandleAsync(GetPunchQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return await punches.FindAsync(query.PublicId, scope, cancellationToken) is { } punch
            ? punch.ToDto()
            : PunchErrors.NotFound;
    }
}

internal sealed class ListPunchesQueryHandler(IPunchLogRepository punches, EmployeeScopeResolver scopes)
    : IQueryHandler<ListPunchesQuery, PagedResult<PunchDto>>
{
    public async Task<PagedResult<PunchDto>> HandleAsync(ListPunchesQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var page = await punches.ListAsync(query, scope, cancellationToken);
        return page.Map(punch => punch.ToDto());
    }
}
