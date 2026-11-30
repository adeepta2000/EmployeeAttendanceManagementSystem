using Attendance.Application.Common.Security;
using Attendance.Application.Leave.Abstractions;
using Attendance.Application.Leave.Applications;
using Attendance.Application.Leave.Balances;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Shared.Paging;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class LeaveBalanceRepository(AttendanceDbContext db) : ILeaveBalanceRepository
{
    public async Task<IReadOnlyList<LeaveBalance>> FindAsync(
        long employeeId, long leaveTypeId, IReadOnlyCollection<int> years, CancellationToken cancellationToken)
    {
        if (years.Count == 0)
        {
            return [];
        }

        var wanted = years.ToArray();
        return await db.LeaveBalances
            .Include(b => b.LeaveType)
            .Where(b => b.EmployeeId == employeeId && b.LeaveTypeId == leaveTypeId && wanted.Contains(b.Year))
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<LeaveBalance>> ListAsync(ListLeaveBalancesQuery query, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var balances = db.LeaveBalances.AsNoTracking().InScope(scope).Where(b => b.Year == query.Year);

        if (query.EmployeeId is { } employeeId)
        {
            balances = balances.Where(b => b.Employee.PublicId == employeeId);
        }

        if (query.LeaveTypeId is { } leaveTypeId)
        {
            balances = balances.Where(b => b.LeaveType.PublicId == leaveTypeId);
        }

        var total = await balances.CountAsync(cancellationToken);
        var items = await balances
            .Include(b => b.Employee)
            .Include(b => b.LeaveType)
            .OrderBy(b => b.Employee.EmployeeCode)
            .ThenBy(b => b.LeaveType.Code)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<LeaveBalance>(items, query.Page, query.PageSize, total);
    }

    public async Task<IReadOnlyList<long>> FindEmployeeIdsForYearAsync(int year, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        return await db.Employees.AsNoTracking()
            .InScope(scope)
            .Where(e => e.IsActive && e.JoiningDate <= last && (e.SeparationDate == null || e.SeparationDate >= first))
            .OrderBy(e => e.Id)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LeaveBalance>> ListForYearAsync(int year, IReadOnlyCollection<long> leaveTypeIds, CancellationToken cancellationToken)
    {
        if (leaveTypeIds.Count == 0)
        {
            return [];
        }

        var ids = leaveTypeIds.ToArray();
        return await db.LeaveBalances.AsNoTracking()
            .Where(b => b.Year == year && ids.Contains(b.LeaveTypeId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LeaveBalance>> ListForAsync(
        IReadOnlyCollection<long> employeeIds,
        IReadOnlyCollection<long> leaveTypeIds,
        IReadOnlyCollection<int> years,
        CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0 || leaveTypeIds.Count == 0 || years.Count == 0)
        {
            return [];
        }

        var employees = employeeIds.ToArray();
        var types = leaveTypeIds.ToArray();
        var wanted = years.ToArray();
        return await db.LeaveBalances.AsNoTracking()
            .Where(b => employees.Contains(b.EmployeeId) && types.Contains(b.LeaveTypeId) && wanted.Contains(b.Year))
            .ToListAsync(cancellationToken);
    }

    public void Add(LeaveBalance balance) => db.LeaveBalances.Add(balance);

    public void AddRange(IEnumerable<LeaveBalance> balances) => db.LeaveBalances.AddRange(balances);
}

internal sealed class LeaveApplicationRepository(AttendanceDbContext db) : ILeaveApplicationRepository
{
    private static readonly LeaveApplicationStatus[] LiveStatuses =
    [
        LeaveApplicationStatus.Pending,
        LeaveApplicationStatus.ManagerApproved,
        LeaveApplicationStatus.Approved,
    ];

    public Task<LeaveApplication?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken) =>
        Loaded(db.LeaveApplications)
            .InScope(scope)
            .SingleOrDefaultAsync(a => a.PublicId == publicId, cancellationToken);

    public async Task<PagedResult<LeaveApplication>> ListAsync(
        ListLeaveApplicationsQuery query, EmployeeScope scope, LeaveInbox? inbox, CancellationToken cancellationToken)
    {
        var applications = db.LeaveApplications.AsNoTracking().InScope(scope);

        if (query.EmployeeId is { } employeeId)
        {
            applications = applications.Where(a => a.Employee.PublicId == employeeId);
        }

        if (query.Status is { } status)
        {
            applications = applications.Where(a => a.Status == status);
        }

        if (query.LeaveTypeId is { } leaveTypeId)
        {
            applications = applications.Where(a => a.LeaveType.PublicId == leaveTypeId);
        }

        if (query.FromDate is { } from)
        {
            applications = applications.Where(a => a.ToDate >= from);
        }

        if (query.ToDate is { } to)
        {
            applications = applications.Where(a => a.FromDate <= to);
        }

        if (inbox is { } mine)
        {
            var me = mine.ApproverEmployeeId;
            var company = mine.CompanyScope;
            applications = applications.Where(a => a.EmployeeId != me
                && ((a.Status == LeaveApplicationStatus.Pending
                        && (a.Employee.ReportingManagerId == me
                            || (company && (a.Employee.ReportingManagerId == null || !a.Employee.ReportingManager!.IsActive))))
                    || (company
                        && a.Status == LeaveApplicationStatus.ManagerApproved
                        && !a.Approvals.Any(p => p.ApproverId == me))));
        }

        var total = await applications.CountAsync(cancellationToken);
        var ordered = inbox is null
            ? Loaded(applications).OrderByDescending(a => a.FromDate)
            : Loaded(applications).OrderBy(a => a.FromDate);
        var items = await ordered
            .ThenBy(a => a.Employee.EmployeeCode)
            .ThenByDescending(a => a.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return new PagedResult<LeaveApplication>(items, query.Page, query.PageSize, total);
    }

    public Task<LeaveApplication?> FindOverlappingAsync(long employeeId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.LeaveApplications.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId
                && LiveStatuses.Contains(a.Status)
                && a.FromDate <= to
                && a.ToDate >= from)
            .OrderBy(a => a.FromDate)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Employee?> FindEmployeeAsync(long employeeId, CancellationToken cancellationToken) =>
        db.Employees.SingleOrDefaultAsync(e => e.Id == employeeId, cancellationToken);

    public void Add(LeaveApplication application) => db.LeaveApplications.Add(application);

    /// <summary>
    /// With employee, leave type, approvals and their approvers, and every day, released ones included: they
    /// are the application's history, and rejecting or cancelling changes them, so they must be tracked too.
    /// </summary>
    private static IQueryable<LeaveApplication> Loaded(IQueryable<LeaveApplication> applications) =>
        applications
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .Where(a => !a.IsDeleted)
            .Include(a => a.Employee)
            .Include(a => a.LeaveType)
            .Include(a => a.Days.OrderBy(d => d.LeaveDate))
            .Include(a => a.Approvals.OrderBy(p => p.ActionedAtUtc).ThenBy(p => p.Id))
            .ThenInclude(p => p.Approver);
}
