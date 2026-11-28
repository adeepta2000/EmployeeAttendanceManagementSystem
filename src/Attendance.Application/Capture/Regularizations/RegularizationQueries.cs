using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Scheduling;
using Attendance.Domain.Capture;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Capture.Regularizations;

/// <summary>One regularization request, if its employee is in the caller's scope (FR-8.3); NotFound otherwise.</summary>
public sealed record GetRegularizationQuery(Guid PublicId) : IQuery<Result<RegularizationDto>>;

/// <summary>
/// A page of the regularization requests in the caller's scope, newest attendance date first: an employee
/// sees their own, a manager their reporting tree's, HR everyone's (FR-8.3). The approvals inbox is
/// <c>status=Pending</c>.
/// </summary>
/// <param name="EmployeeId">PublicId of one employee; one outside the caller's scope never matches.</param>
public sealed record ListRegularizationsQuery(
    Guid? EmployeeId = null,
    RegularizationStatus? Status = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = ListRegularizationsQuery.DefaultPageSize)
    : IQuery<PagedResult<RegularizationDto>>
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxPage = 100_000;
}

internal sealed class ListRegularizationsQueryValidator : AbstractValidator<ListRegularizationsQuery>
{
    public ListRegularizationsQueryValidator()
    {
        RuleFor(q => q.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(q => q.Status).IsInEnum();
        RuleFor(q => q.FromDate!.Value).MustBeScheduleDate().When(q => q.FromDate.HasValue).OverridePropertyName(nameof(ListRegularizationsQuery.FromDate));
        RuleFor(q => q.ToDate!.Value).MustBeScheduleDate().When(q => q.ToDate.HasValue).OverridePropertyName(nameof(ListRegularizationsQuery.ToDate));
        RuleFor(q => q.ToDate)
            .GreaterThanOrEqualTo(q => q.FromDate)
            .When(q => q.FromDate.HasValue && q.ToDate.HasValue)
            .WithMessage("'To Date' must be on or after the start date.");
        RuleFor(q => q.Page).InclusiveBetween(1, ListRegularizationsQuery.MaxPage);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListRegularizationsQuery.MaxPageSize);
    }
}

internal sealed class GetRegularizationQueryHandler(IRegularizationRepository regularizations, EmployeeScopeResolver scopes)
    : IQueryHandler<GetRegularizationQuery, Result<RegularizationDto>>
{
    public async Task<Result<RegularizationDto>> HandleAsync(GetRegularizationQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return await regularizations.FindAsync(query.PublicId, scope, cancellationToken) is { } regularization
            ? regularization.ToDto()
            : RegularizationErrors.NotFound;
    }
}

internal sealed class ListRegularizationsQueryHandler(IRegularizationRepository regularizations, EmployeeScopeResolver scopes)
    : IQueryHandler<ListRegularizationsQuery, PagedResult<RegularizationDto>>
{
    public async Task<PagedResult<RegularizationDto>> HandleAsync(ListRegularizationsQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var page = await regularizations.ListAsync(query, scope, cancellationToken);
        return page.Map(regularization => regularization.ToDto());
    }
}
