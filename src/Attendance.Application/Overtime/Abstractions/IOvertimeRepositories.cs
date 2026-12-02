using Attendance.Application.Common.Security;
using Attendance.Application.Overtime.Authorizations;
using Attendance.Application.Overtime.Records;
using Attendance.Application.Overtime.Rules;
using Attendance.Domain.Organization;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Paging;

namespace Attendance.Application.Overtime.Abstractions;

/// <summary>OT rules (FR-5.1 to FR-5.5). Company configuration: not data-scoped.</summary>
public interface IOvertimeRuleRepository
{
    /// <summary>A rule with its department loaded. Tracked.</summary>
    Task<OvertimeRule?> FindAsync(Guid publicId, CancellationToken cancellationToken);

    /// <summary>
    /// The matching rules with their departments: company defaults first, then by department name, day type
    /// and newest start. Not tracked.
    /// </summary>
    Task<IReadOnlyList<OvertimeRule>> ListAsync(ListOvertimeRulesQuery query, CancellationToken cancellationToken);

    /// <summary>Every rule, active or not, with its department, for <see cref="OvertimeRuleBook"/>. Not tracked.</summary>
    Task<IReadOnlyList<OvertimeRule>> ListAllAsync(CancellationToken cancellationToken);

    /// <summary>The active rules for this department (null: company defaults) and day type. Tracked.</summary>
    Task<IReadOnlyList<OvertimeRule>> ListActiveInScopeAsync(long? departmentId, DayType dayType, CancellationToken cancellationToken);

    /// <summary>The earliest and latest dates of OT records (removed ones included) calculated with the rule; null if none.</summary>
    Task<(DateOnly First, DateOnly Last)?> FindRecordDateRangeAsync(long ruleId, CancellationToken cancellationToken);

    void Add(OvertimeRule rule);
}

/// <summary>
/// OT authorizations (FR-5.5). Every lookup by PublicId takes the caller's scope (FR-8.3) and applies it to the
/// authorization's employee, so one of someone outside the scope reads as not found.
/// </summary>
public interface IOvertimeAuthorizationRepository
{
    /// <summary>An authorization inside <paramref name="scope"/>, with its employee, requester and canceller. Tracked.</summary>
    Task<OvertimeAuthorization?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>One page of the authorizations inside <paramref name="scope"/> that match, newest date first. Not tracked.</summary>
    Task<PagedResult<OvertimeAuthorization>> ListAsync(
        ListOvertimeAuthorizationsQuery query, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>True when the employee already has an authorization in force for the date.</summary>
    Task<bool> AuthorizedExistsAsync(long employeeId, DateOnly date, CancellationToken cancellationToken);

    void Add(OvertimeAuthorization authorization);
}

/// <summary>
/// OT records (FR-5.6). Every lookup by PublicId takes the caller's scope (FR-8.3) and applies it to the
/// record's employee, so a record of someone outside the scope reads as not found.
/// </summary>
public interface IOvertimeRecordRepository
{
    /// <summary>
    /// A live record inside <paramref name="scope"/>, with its employee, rule, approver and overrider. Tracked.
    /// </summary>
    Task<OvertimeRecord?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// One page of the live records inside <paramref name="scope"/> that match, in the query's order (the inbox:
    /// oldest date first), narrowed to <paramref name="inbox"/> when given. Not tracked.
    /// </summary>
    Task<PagedResult<OvertimeRecord>> ListAsync(
        ListOvertimeRecordsQuery query, EmployeeScope scope, OvertimeInbox? inbox, CancellationToken cancellationToken);

    /// <summary>The employee's records of the month, removed ones included, with their rules. Tracked.</summary>
    Task<IReadOnlyList<OvertimeRecord>> ListMonthAsync(long employeeId, int year, int month, CancellationToken cancellationToken);

    /// <summary>The employee by internal ID, active or not. Tracked.</summary>
    Task<Employee?> FindEmployeeAsync(long employeeId, CancellationToken cancellationToken);
}
