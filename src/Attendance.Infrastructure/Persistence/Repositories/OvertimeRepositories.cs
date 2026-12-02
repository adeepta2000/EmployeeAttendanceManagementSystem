using Attendance.Application.Common.Security;
using Attendance.Application.Overtime.Abstractions;
using Attendance.Application.Overtime.Authorizations;
using Attendance.Application.Overtime.Records;
using Attendance.Application.Overtime.Rules;
using Attendance.Domain.Organization;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Paging;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class OvertimeRuleRepository(AttendanceDbContext db) : IOvertimeRuleRepository
{
    public Task<OvertimeRule?> FindAsync(Guid publicId, CancellationToken cancellationToken) =>
        db.OvertimeRules.Include(r => r.Department).SingleOrDefaultAsync(r => r.PublicId == publicId, cancellationToken);

    public async Task<IReadOnlyList<OvertimeRule>> ListAsync(ListOvertimeRulesQuery query, CancellationToken cancellationToken)
    {
        var rules = db.OvertimeRules.AsNoTracking().Include(r => r.Department).AsQueryable();

        if (query.DepartmentId is { } departmentId)
        {
            rules = rules.Where(r => r.Department != null && r.Department.PublicId == departmentId);
        }

        if (query.CompanyDefault is { } companyDefault)
        {
            rules = rules.Where(r => (r.DepartmentId == null) == companyDefault);
        }

        if (query.DayType is { } dayType)
        {
            rules = rules.Where(r => r.DayType == dayType);
        }

        if (query.IsActive is { } isActive)
        {
            rules = rules.Where(r => r.IsActive == isActive);
        }

        if (query.EffectiveOn is { } date)
        {
            rules = rules.Where(r => r.EffectiveFrom <= date && (r.EffectiveTo == null || r.EffectiveTo >= date));
        }

        return await rules
            .OrderBy(r => r.DepartmentId == null ? 0 : 1)
            .ThenBy(r => r.Department!.Name)
            .ThenBy(r => r.DayType)
            .ThenByDescending(r => r.EffectiveFrom)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OvertimeRule>> ListAllAsync(CancellationToken cancellationToken) =>
        await db.OvertimeRules.AsNoTracking().Include(r => r.Department).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OvertimeRule>> ListActiveInScopeAsync(
        long? departmentId, DayType dayType, CancellationToken cancellationToken) =>
        await db.OvertimeRules
            .Where(r => r.IsActive && r.DepartmentId == departmentId && r.DayType == dayType)
            .ToListAsync(cancellationToken);

    public async Task<(DateOnly First, DateOnly Last)?> FindRecordDateRangeAsync(long ruleId, CancellationToken cancellationToken)
    {
        // Removed records too: their dates were calculated with the rule, and may be restored with it.
        var range = await db.OvertimeRecords
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .Where(r => r.OvertimeRuleId == ruleId)
            .GroupBy(_ => 1)
            .Select(g => new { First = g.Min(r => r.AttendanceDate), Last = g.Max(r => r.AttendanceDate) })
            .SingleOrDefaultAsync(cancellationToken);

        return range is null ? null : (range.First, range.Last);
    }

    public void Add(OvertimeRule rule) => db.OvertimeRules.Add(rule);
}

internal sealed class OvertimeAuthorizationRepository(AttendanceDbContext db) : IOvertimeAuthorizationRepository
{
    public Task<OvertimeAuthorization?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken) =>
        Loaded(db.OvertimeAuthorizations)
            .InScope(scope)
            .SingleOrDefaultAsync(a => a.PublicId == publicId, cancellationToken);

    public async Task<PagedResult<OvertimeAuthorization>> ListAsync(
        ListOvertimeAuthorizationsQuery query, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var authorizations = db.OvertimeAuthorizations.AsNoTracking().InScope(scope);

        if (query.EmployeeId is { } employeeId)
        {
            authorizations = authorizations.Where(a => a.Employee.PublicId == employeeId);
        }

        if (query.Status is { } status)
        {
            authorizations = authorizations.Where(a => a.Status == status);
        }

        if (query.FromDate is { } from)
        {
            authorizations = authorizations.Where(a => a.AuthorizationDate >= from);
        }

        if (query.ToDate is { } to)
        {
            authorizations = authorizations.Where(a => a.AuthorizationDate <= to);
        }

        var totalCount = await authorizations.CountAsync(cancellationToken);
        var items = await Loaded(authorizations)
            .OrderByDescending(a => a.AuthorizationDate)
            .ThenBy(a => a.Employee.EmployeeCode)
            .ThenByDescending(a => a.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<OvertimeAuthorization>(items, query.Page, query.PageSize, totalCount);
    }

    public Task<bool> AuthorizedExistsAsync(long employeeId, DateOnly date, CancellationToken cancellationToken) =>
        db.OvertimeAuthorizations.AnyAsync(
            a => a.EmployeeId == employeeId && a.AuthorizationDate == date && a.Status == OvertimeAuthorizationStatus.Authorized,
            cancellationToken);

    public void Add(OvertimeAuthorization authorization) => db.OvertimeAuthorizations.Add(authorization);

    private static IQueryable<OvertimeAuthorization> Loaded(IQueryable<OvertimeAuthorization> authorizations) =>
        authorizations
            .Include(a => a.Employee)
            .Include(a => a.RequestedBy)
            .Include(a => a.CancelledBy);
}

internal sealed class OvertimeRecordRepository(AttendanceDbContext db) : IOvertimeRecordRepository
{
    public Task<OvertimeRecord?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken) =>
        Loaded(db.OvertimeRecords)
            .InScope(scope)
            .SingleOrDefaultAsync(r => r.PublicId == publicId, cancellationToken);

    public async Task<PagedResult<OvertimeRecord>> ListAsync(
        ListOvertimeRecordsQuery query, EmployeeScope scope, OvertimeInbox? inbox, CancellationToken cancellationToken)
    {
        var records = db.OvertimeRecords.AsNoTracking().InScope(scope);

        if (query.DepartmentId is { } departmentId)
        {
            records = records.Where(r => r.Employee.Department.PublicId == departmentId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // Contains becomes a parameterized LIKE with wildcards in the term escaped.
            var term = query.Search.Trim();
            records = records.Where(r =>
                r.Employee.EmployeeCode.Contains(term)
                || r.Employee.FirstName.Contains(term)
                || r.Employee.LastName.Contains(term)
                || (r.Employee.FirstName + " " + r.Employee.LastName).Contains(term));
        }

        if (inbox is { } mine)
        {
            var me = mine.ApproverEmployeeId;
            var company = mine.CompanyScope;
            records = records.Where(r => r.EmployeeId != me
                && r.Status == OvertimeRecordStatus.Pending
                && (r.Employee.ReportingManagerId == me
                    || (company && (r.Employee.ReportingManagerId == null || !r.Employee.ReportingManager!.IsActive))));
        }

        if (query.EmployeeId is { } employeeId)
        {
            records = records.Where(r => r.Employee.PublicId == employeeId);
        }

        if (query.Status is { } status)
        {
            records = records.Where(r => r.Status == status);
        }

        if (query.FromDate is { } from)
        {
            records = records.Where(r => r.AttendanceDate >= from);
        }

        if (query.ToDate is { } to)
        {
            records = records.Where(r => r.AttendanceDate <= to);
        }

        if (query.ExceedsCap is { } exceedsCap)
        {
            records = records.Where(r => (r.ExceedsDailyCap || r.ExceedsMonthlyCap) == exceedsCap);
        }

        if (query.AwaitingOverride is { } awaitingOverride)
        {
            records = records.Where(r =>
                ((r.ExceedsDailyCap || r.ExceedsMonthlyCap)
                    && r.CapOverriddenAtUtc == null
                    && r.Status != OvertimeRecordStatus.Rejected) == awaitingOverride);
        }

        if (query.PayrollReady is { } payrollReady)
        {
            // OvertimeRecord.IsPayrollReady, in SQL.
            records = records.Where(r =>
                (r.Status == OvertimeRecordStatus.Approved
                    && (!(r.ExceedsDailyCap || r.ExceedsMonthlyCap) || r.CapOverriddenAtUtc != null)) == payrollReady);
        }

        var totalCount = await records.CountAsync(cancellationToken);
        var loaded = Loaded(records);
        var ordered = inbox is not null
            ? loaded.OrderBy(r => r.AttendanceDate)
            : query.Order == OvertimeRecordOrder.Attention
                // Screen 23: a cap breach HR hasn't released (the AwaitingOverride filter, in SQL), then the
                // manager's pending decisions, then everything decided.
                ? loaded
                    .OrderBy(r => (r.ExceedsDailyCap || r.ExceedsMonthlyCap)
                            && r.CapOverriddenAtUtc == null
                            && r.Status != OvertimeRecordStatus.Rejected
                        ? 0
                        : r.Status == OvertimeRecordStatus.Pending ? 1 : 2)
                    .ThenBy(r => r.AttendanceDate)
                : loaded.OrderByDescending(r => r.AttendanceDate);
        var items = await ordered
            .ThenBy(r => r.Employee.EmployeeCode)
            .ThenBy(r => r.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<OvertimeRecord>(items, query.Page, query.PageSize, totalCount);
    }

    public async Task<IReadOnlyList<OvertimeRecord>> ListMonthAsync(long employeeId, int year, int month, CancellationToken cancellationToken)
    {
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        return await db.OvertimeRecords
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .Where(r => r.EmployeeId == employeeId && r.AttendanceDate >= first && r.AttendanceDate <= last)
            .ToListAsync(cancellationToken);
    }

    public Task<Employee?> FindEmployeeAsync(long employeeId, CancellationToken cancellationToken) =>
        db.Employees.SingleOrDefaultAsync(e => e.Id == employeeId, cancellationToken);

    private static IQueryable<OvertimeRecord> Loaded(IQueryable<OvertimeRecord> records) =>
        records
            .Include(r => r.Employee)
            .Include(r => r.OvertimeRule)
            .Include(r => r.Approver)
            .Include(r => r.CapOverriddenBy);
}

/// <summary>The caller's data scope (FR-8.3) applied in SQL to the employee of an OT authorization or record.</summary>
internal static class OvertimeScopeExtensions
{
    public static IQueryable<OvertimeAuthorization> InScope(this IQueryable<OvertimeAuthorization> authorizations, EmployeeScope scope)
    {
        if (scope.IsCompanyWide)
        {
            return authorizations;
        }

        var ids = scope.EmployeeIds.ToArray();
        return authorizations.Where(a => EF.Parameter(ids).Contains(a.EmployeeId));
    }

    public static IQueryable<OvertimeRecord> InScope(this IQueryable<OvertimeRecord> records, EmployeeScope scope)
    {
        if (scope.IsCompanyWide)
        {
            return records;
        }

        var ids = scope.EmployeeIds.ToArray();
        return records.Where(r => EF.Parameter(ids).Contains(r.EmployeeId));
    }
}
