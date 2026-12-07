using Attendance.Application.Common.Files;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Leave.Abstractions;
using Attendance.Application.Organization.Abstractions;
using Attendance.Domain.Identity;
using Attendance.Domain.Leave;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Leave.Applications;

/// <summary>
/// What an application of the caller's would take, before submitting it (screen 9): the working days counted,
/// the weekly offs and holidays excluded, the balance after approval and every reason the submit would be
/// refused. Nothing is saved or reserved.
/// </summary>
public sealed record PreviewLeaveApplicationQuery(
    Guid LeaveTypeId,
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsHalfDayStart,
    bool IsHalfDayEnd)
    : IQuery<Result<LeavePreviewDto>>;

/// <summary>One application, if its applicant is in the caller's scope (FR-8.3); NotFound otherwise.</summary>
public sealed record GetLeaveApplicationQuery(Guid PublicId) : IQuery<Result<LeaveApplicationDto>>;

/// <summary>An application's attachment, if its applicant is in the caller's scope; NotFound otherwise or without one.</summary>
public sealed record GetLeaveAttachmentQuery(Guid PublicId) : IQuery<Result<LeaveAttachment>>;

/// <summary>
/// A page of the applications in the caller's scope, newest first day first: an employee sees their own, a
/// manager their reporting tree's, HR everyone's (FR-8.3). A manager's inbox is <c>status=Pending</c>; HR's is
/// <c>status=ManagerApproved</c>.
/// </summary>
/// <param name="FromDate">With <paramref name="ToDate"/>: only applications whose range shares a date with it.</param>
/// <param name="AwaitingMe">
/// True for the caller's approvals inbox (screen 14), soonest first day first; see <see cref="LeaveInbox"/>. Empty
/// for a caller without <c>leave.approve</c> or an employee record.
/// </param>
public sealed record ListLeaveApplicationsQuery(
    Guid? EmployeeId = null,
    LeaveApplicationStatus? Status = null,
    Guid? LeaveTypeId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = ListLeaveApplicationsQuery.DefaultPageSize,
    bool AwaitingMe = false)
    : IQuery<PagedResult<LeaveApplicationDto>>
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

internal sealed class PreviewLeaveApplicationQueryValidator : AbstractValidator<PreviewLeaveApplicationQuery>
{
    public PreviewLeaveApplicationQueryValidator()
    {
        RuleFor(q => q.LeaveTypeId).NotEmpty();
        RuleFor(q => q.FromDate).InclusiveBetween(new DateOnly(LeaveYear.Earliest, 1, 1), new DateOnly(LeaveYear.Latest, 12, 31));
        RuleFor(q => q.ToDate).InclusiveBetween(new DateOnly(LeaveYear.Earliest, 1, 1), new DateOnly(LeaveYear.Latest, 12, 31));
    }
}

internal sealed class ListLeaveApplicationsQueryValidator : AbstractValidator<ListLeaveApplicationsQuery>
{
    public ListLeaveApplicationsQueryValidator()
    {
        RuleFor(q => q.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(q => q.LeaveTypeId).NotEqual(Guid.Empty);
        RuleFor(q => q.Status).IsInEnum();
        RuleFor(q => q.ToDate)
            .GreaterThanOrEqualTo(q => q.FromDate)
            .When(q => q.FromDate.HasValue && q.ToDate.HasValue)
            .WithMessage("'To Date' must be on or after the start date.");
        RuleFor(q => q.Page).InclusiveBetween(1, 100_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListLeaveApplicationsQuery.MaxPageSize);
    }
}

internal sealed class PreviewLeaveApplicationQueryHandler(
    ILeaveApplicationRepository applications,
    IMasterDataRepository<LeaveType> leaveTypes,
    LeaveApplicationPlanner planner,
    IUserContextService userContext)
    : IQueryHandler<PreviewLeaveApplicationQuery, Result<LeavePreviewDto>>
{
    public async Task<Result<LeavePreviewDto>> HandleAsync(PreviewLeaveApplicationQuery query, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        var employee = current.EmployeeId is { } employeeId ? await applications.FindEmployeeAsync(employeeId, cancellationToken) : null;
        if (employee is not { IsActive: true })
        {
            return LeaveErrors.NoEmployeeRecord;
        }

        var leaveType = await leaveTypes.FindAsync(query.LeaveTypeId, cancellationToken);
        if (leaveType is null)
        {
            return LeaveErrors.LeaveTypeNotFound;
        }

        var plan = await planner.PlanAsync(
            employee, leaveType, query.FromDate, query.ToDate, query.IsHalfDayStart, query.IsHalfDayEnd, hasAttachment: null, cancellationToken);
        return plan.ToPreview(query.FromDate, query.ToDate);
    }
}

internal sealed class GetLeaveApplicationQueryHandler(
    ILeaveApplicationRepository applications,
    EmployeeScopeResolver scopes,
    IUserContextService userContext,
    LeaveApplicationBalances balances)
    : IQueryHandler<GetLeaveApplicationQuery, Result<LeaveApplicationDto>>
{
    public async Task<Result<LeaveApplicationDto>> HandleAsync(GetLeaveApplicationQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        if (await applications.FindAsync(query.PublicId, scope, cancellationToken) is not { } application)
        {
            return LeaveErrors.NotFound;
        }

        var current = await userContext.GetCurrentAsync(cancellationToken);
        var after = await balances.AfterApprovalAsync([application], cancellationToken);
        return application.ToDto().ForReader(current, application) with { Balances = after.GetValueOrDefault(application.Id) };
    }
}

internal sealed class GetLeaveAttachmentQueryHandler(
    ILeaveApplicationRepository applications, EmployeeScopeResolver scopes, IUserContextService userContext, IFileStore files)
    : IQueryHandler<GetLeaveAttachmentQuery, Result<LeaveAttachment>>
{
    public async Task<Result<LeaveAttachment>> HandleAsync(GetLeaveAttachmentQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var application = await applications.FindAsync(query.PublicId, scope, cancellationToken);
        if (application is null)
        {
            return LeaveErrors.NotFound;
        }

        // The document may be medical: it is for the applicant and the people who decide leave (SA-14). Anyone else
        // in scope gets the same 404 as for an application they can't see.
        if (!LeavePrivacy.MayReadPrivate(await userContext.GetCurrentAsync(cancellationToken), application))
        {
            return LeaveErrors.NotFound;
        }

        if (application.AttachmentPath is not { } path || await files.OpenReadAsync(path, cancellationToken) is not { } content)
        {
            return LeaveErrors.AttachmentNotFound;
        }

        return new LeaveAttachment(
            content,
            LeaveAttachmentRules.ContentTypeOf(path),
            $"leave-{application.FromDate:yyyy-MM-dd}-{application.PublicId.ToString("N")[..8]}{Path.GetExtension(path)}");
    }
}

internal sealed class ListLeaveApplicationsQueryHandler(
    ILeaveApplicationRepository applications,
    EmployeeScopeResolver scopes,
    IUserContextService userContext,
    LeaveApplicationBalances balances)
    : IQueryHandler<ListLeaveApplicationsQuery, PagedResult<LeaveApplicationDto>>
{
    public async Task<PagedResult<LeaveApplicationDto>> HandleAsync(ListLeaveApplicationsQuery query, CancellationToken cancellationToken)
    {
        LeaveInbox? inbox = null;
        if (query.AwaitingMe)
        {
            var current = await userContext.GetCurrentAsync(cancellationToken);
            if (current.EmployeeId is not { } approverId || !current.HasPermission(Permissions.Leave.Approve))
            {
                return new PagedResult<LeaveApplicationDto>([], query.Page, query.PageSize, 0);
            }

            inbox = new LeaveInbox(approverId, current.HasPermission(Permissions.Scope.Company));
        }

        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var page = await applications.ListAsync(query, scope, inbox, cancellationToken);
        var reader = await userContext.GetCurrentAsync(cancellationToken);
        var after = await balances.AfterApprovalAsync(page.Items, cancellationToken);
        return page.Map(a => a.ToDto().ForReader(reader, a) with { Balances = after.GetValueOrDefault(a.Id) });
    }
}

/// <summary>
/// Need to know (security audit SA-14): an application's reason and document may be medical, so they are for the
/// applicant and for holders of <c>leave.approve</c> (who already have the applicant in scope). Others who can see the
/// application through <c>employee.read</c>, such as the IT admin or a custom reporting role, see that it exists, its
/// dates and status, but not why.
/// </summary>
internal static class LeavePrivacy
{
    public static bool MayReadPrivate(UserContext reader, LeaveApplication application) =>
        reader.EmployeeId == application.EmployeeId || reader.HasPermission(Permissions.Leave.Approve);

    public static LeaveApplicationDto ForReader(this LeaveApplicationDto dto, UserContext reader, LeaveApplication application) =>
        MayReadPrivate(reader, application) ? dto : dto with { Reason = null };
}

/// <summary>
/// What an approver can decide now (screen 14), never their own application (BR-09):
/// <list type="bullet">
/// <item>pending applications of their direct reports, the reporting manager being the first level (FR-6.5);</item>
/// <item>with company scope (HR), pending applications of employees without an active reporting manager, and
/// manager-approved applications they didn't approve themselves.</item>
/// </list>
/// Anyone with the applicant in scope may decide the first level, but the inbox lists only what is theirs to
/// decide, so HR's inbox isn't every manager's queue and a manager's isn't their reports' reports'.
/// </summary>
public sealed record LeaveInbox(long ApproverEmployeeId, bool CompanyScope);

/// <summary>
/// The applicant's balance before and after each application is approved, for the approvals inbox (§4.4's
/// "balance after approval"). Only applications waiting for a decision get figures: their days are already
/// reserved (BR-13), so the balance's AvailableDays is what is left once approved, and adding the days back
/// gives what was available without it.
/// </summary>
internal sealed class LeaveApplicationBalances(ILeaveBalanceRepository balances)
{
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<LeaveBalanceImpactDto>>> AfterApprovalAsync(
        IReadOnlyCollection<LeaveApplication> applications, CancellationToken cancellationToken)
    {
        var waiting = applications.Where(a => a.HoldsReservation).ToList();
        if (waiting.Count == 0)
        {
            return new Dictionary<long, IReadOnlyList<LeaveBalanceImpactDto>>();
        }

        var found = await balances.ListForAsync(
            waiting.Select(a => a.EmployeeId).ToHashSet(),
            waiting.Select(a => a.LeaveTypeId).ToHashSet(),
            waiting.SelectMany(a => a.DaysByYear().Keys).ToHashSet(),
            cancellationToken);
        var byKey = found.ToDictionary(b => (b.EmployeeId, b.LeaveTypeId, b.Year));

        return waiting.ToDictionary(
            a => a.Id,
            a => (IReadOnlyList<LeaveBalanceImpactDto>)a.DaysByYear()
                .OrderBy(year => year.Key)
                .Select(year =>
                {
                    decimal? after = byKey.TryGetValue((a.EmployeeId, a.LeaveTypeId, year.Key), out var balance)
                        ? balance.AvailableDays
                        : null;
                    return new LeaveBalanceImpactDto(year.Key, after + year.Value, year.Value, after);
                })
                .ToList());
    }
}
