using Attendance.Application.Common.Security;
using Attendance.Application.Processing.Abstractions;
using Attendance.Application.Processing.Daily;
using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Shared.Paging;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class AttendanceProcessingRepository(AttendanceDbContext db) : IAttendanceProcessingRepository
{
    public async Task<IReadOnlyList<ProcessingEmployee>> FindEmployeesAsync(
        IReadOnlyCollection<long>? employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var employees = db.Employees.AsNoTracking()
            .Where(e => e.JoiningDate <= to && (e.SeparationDate == null || e.SeparationDate >= from));

        if (employeeIds is not null)
        {
            var ids = employeeIds.ToArray();
            employees = employees.Where(e => EF.Parameter(ids).Contains(e.Id));
        }

        return await employees
            .OrderBy(e => e.Id)
            .Select(e => new ProcessingEmployee(e.Id, e.DepartmentId, e.JoiningDate, e.SeparationDate))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProcessingPunch>> LoadPunchesAsync(
        IReadOnlyCollection<long> employeeIds, DateTime fromLocal, DateTime toLocal, CancellationToken cancellationToken)
    {
        var ids = employeeIds.ToArray();

        // A seek on IX_PunchLogs_Employee_Time per employee.
        return await db.PunchLogs.AsNoTracking()
            .Where(p => EF.Parameter(ids).Contains(p.EmployeeId) && p.PunchTimeLocal >= fromLocal && p.PunchTimeLocal < toLocal)
            .Select(p => new ProcessingPunch(p.EmployeeId, p.PunchTimeLocal, p.PunchType))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AttendanceRegularization>> LoadApprovedRegularizationsAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var ids = employeeIds.ToArray();
        return await db.AttendanceRegularizations
            .Where(r => EF.Parameter(ids).Contains(r.EmployeeId)
                && r.AttendanceDate >= from
                && r.AttendanceDate <= to
                && r.Status == RegularizationStatus.Approved)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProcessingLeaveDay>> LoadApprovedLeaveDaysAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var ids = employeeIds.ToArray();

        // Live days only (the soft-delete filter): a rejected or cancelled application's days are released.
        // A seek on UX_LeaveApplicationDays_Employee_Date per employee.
        return await db.LeaveApplicationDays.AsNoTracking()
            .Where(d => EF.Parameter(ids).Contains(d.EmployeeId)
                && d.LeaveDate >= from
                && d.LeaveDate <= to
                && d.LeaveApplication.Status == LeaveApplicationStatus.Approved)
            .Select(d => new ProcessingLeaveDay(d.EmployeeId, d.LeaveDate, d.DayPortion, d.LeaveApplicationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AttendanceDaily>> LoadDailyAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var ids = employeeIds.ToArray();

        // Removed rows too: the unique key covers them, so a date that is processable again restores its row.
        return await db.AttendanceDaily
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .Where(d => EF.Parameter(ids).Contains(d.EmployeeId) && d.AttendanceDate >= from && d.AttendanceDate <= to)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<long>?> ResolveEmployeeIdsAsync(
        IReadOnlyCollection<Guid> publicIds, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var wanted = publicIds.ToArray();
        var ids = await db.Employees.AsNoTracking()
            .InScope(scope)
            .Where(e => EF.Parameter(wanted).Contains(e.PublicId))
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        return ids.Count == wanted.Length ? ids : null;
    }

    public async Task<DepartmentEmployees?> FindDepartmentEmployeeIdsAsync(
        Guid departmentId, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking()
            .Where(d => d.PublicId == departmentId)
            .Select(d => (long?)d.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (department is not { } id)
        {
            return null;
        }

        var employeeIds = await db.Employees.AsNoTracking()
            .InScope(scope)
            .Where(e => e.DepartmentId == id)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        return new DepartmentEmployees(id, employeeIds);
    }

    public Task<int> CountDailyAsync(IReadOnlyCollection<long>? employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rows = db.AttendanceDaily.Where(d => d.AttendanceDate >= from && d.AttendanceDate <= to);
        if (employeeIds is not null)
        {
            var ids = employeeIds.ToArray();
            rows = rows.Where(d => EF.Parameter(ids).Contains(d.EmployeeId));
        }

        return rows.CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProcessingOvertimeAuthorization>> LoadOvertimeAuthorizationsAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var ids = employeeIds.ToArray();

        // At most one in force per employee and date (UX_OvertimeAuthorizations_Employee_Date_Authorized).
        return await db.OvertimeAuthorizations.AsNoTracking()
            .Where(a => EF.Parameter(ids).Contains(a.EmployeeId)
                && a.AuthorizationDate >= from
                && a.AuthorizationDate <= to
                && a.Status == OvertimeAuthorizationStatus.Authorized)
            .Select(a => new ProcessingOvertimeAuthorization(a.EmployeeId, a.AuthorizationDate, a.AuthorizedMinutes))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OvertimeRecord>> LoadOvertimeRecordsAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var ids = employeeIds.ToArray();

        // Removed records too: the unique key covers them, so a date with OT again restores its record.
        return await db.OvertimeRecords
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .Where(r => EF.Parameter(ids).Contains(r.EmployeeId) && r.AttendanceDate >= from && r.AttendanceDate <= to)
            .ToListAsync(cancellationToken);
    }

    public void Add(AttendanceDaily daily) => db.AttendanceDaily.Add(daily);

    public void Add(OvertimeRecord record) => db.OvertimeRecords.Add(record);
}

internal sealed class ProcessingRunRepository(AttendanceDbContext db) : IProcessingRunRepository
{
    public Task<ProcessingRun?> FindAsync(long id, CancellationToken cancellationToken) =>
        db.ProcessingRuns.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<ProcessingRun?> FindAsync(Guid publicId, long? requestedByUserId, CancellationToken cancellationToken) =>
        Visible(requestedByUserId).SingleOrDefaultAsync(r => r.PublicId == publicId, cancellationToken);

    public async Task<PagedResult<ProcessingRun>> ListAsync(long? requestedByUserId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var runs = Visible(requestedByUserId);
        var total = await runs.CountAsync(cancellationToken);
        var items = await runs
            .OrderByDescending(r => r.QueuedAtUtc)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<ProcessingRun>(items, page, pageSize, total);
    }

    public void Add(ProcessingRun run) => db.ProcessingRuns.Add(run);

    private IQueryable<ProcessingRun> Visible(long? requestedByUserId)
    {
        var runs = db.ProcessingRuns.AsNoTracking()
            .Include(r => r.Department)
            .Include(r => r.Employee)
            .Include(r => r.RequestedByUser).ThenInclude(u => u.Employee)
            .AsQueryable();
        return requestedByUserId is { } userId ? runs.Where(r => r.RequestedByUserId == userId) : runs;
    }
}

internal sealed class AttendanceDailyRepository(AttendanceDbContext db) : IAttendanceDailyRepository
{
    public async Task<PagedResult<AttendanceDaily>> ListAsync(ListAttendanceDailyQuery query, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var rows = Filtered(query.Filter, scope);
        if (query.Status is { } status)
        {
            rows = rows.Where(d => d.Status == status);
        }

        if (query.Late)
        {
            rows = rows.Where(d => d.LateInMinutes > 0);
        }

        if (query.Anomaly)
        {
            rows = rows.Where(d => d.HasAnomaly);
        }

        var total = await rows.CountAsync(cancellationToken);
        var items = await rows
            .Include(d => d.Employee).ThenInclude(e => e.Department)
            .Include(d => d.Shift)
            .OrderByDescending(d => d.AttendanceDate)
            .ThenBy(d => d.Employee.EmployeeCode)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<AttendanceDaily>(items, query.Page, query.PageSize, total);
    }

    public async Task<AttendanceDailySummaryDto> SummarizeAsync(AttendanceDailyFilter filter, EmployeeScope scope, CancellationToken cancellationToken)
    {
        // One grouped query: per status, how many days and their late, anomaly and minute totals.
        var groups = await Filtered(filter, scope)
            .GroupBy(d => d.Status)
            .Select(g => new
            {
                Status = g.Key,
                Days = g.Count(),
                Late = g.Count(d => d.LateInMinutes > 0),
                Anomalies = g.Count(d => d.HasAnomaly),
                Regularized = g.Count(d => d.IsRegularized),
                Worked = g.Sum(d => d.WorkedMinutes),
                Ot = g.Sum(d => d.OtMinutes),
            })
            .ToListAsync(cancellationToken);

        int Count(AttendanceStatus status) => groups.Where(g => g.Status == status).Sum(g => g.Days);

        return new AttendanceDailySummaryDto(
            groups.Sum(g => g.Days),
            Count(AttendanceStatus.Present),
            Count(AttendanceStatus.Absent),
            Count(AttendanceStatus.HalfDay),
            Count(AttendanceStatus.OnLeave),
            Count(AttendanceStatus.WeeklyOff),
            Count(AttendanceStatus.Holiday),
            Count(AttendanceStatus.Pending),
            groups.Sum(g => g.Late),
            groups.Sum(g => g.Anomalies),
            groups.Sum(g => g.Regularized),
            groups.Sum(g => g.Worked),
            groups.Sum(g => g.Ot));
    }

    public Task<AttendanceDaily?> FindAsync(long employeeId, DateOnly date, CancellationToken cancellationToken) =>
        db.AttendanceDaily.AsNoTracking()
            .Include(d => d.Employee).ThenInclude(e => e.Department)
            .Include(d => d.Shift)
            .SingleOrDefaultAsync(d => d.EmployeeId == employeeId && d.AttendanceDate == date, cancellationToken);

    public async Task<IReadOnlyList<PunchLog>> ListPunchesAsync(long employeeId, DateTime fromLocal, DateTime toLocal, CancellationToken cancellationToken) =>
        await db.PunchLogs.AsNoTracking()
            .Include(p => p.Employee)
            .Where(p => p.EmployeeId == employeeId && p.PunchTimeLocal >= fromLocal && p.PunchTimeLocal < toLocal)
            .OrderBy(p => p.PunchTimeLocal)
            .ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AttendanceRegularization>> ListRegularizationsAsync(long employeeId, DateOnly date, CancellationToken cancellationToken) =>
        await db.AttendanceRegularizations.AsNoTracking()
            .Include(r => r.Employee)
            .Include(r => r.Approver)
            .Where(r => r.EmployeeId == employeeId && r.AttendanceDate == date)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(cancellationToken);

    private IQueryable<AttendanceDaily> Filtered(AttendanceDailyFilter filter, EmployeeScope scope)
    {
        var rows = db.AttendanceDaily.AsNoTracking()
            .InScope(scope)
            .Where(d => d.AttendanceDate >= filter.FromDate && d.AttendanceDate <= filter.ToDate);

        if (filter.EmployeeId is { } employeeId)
        {
            rows = rows.Where(d => d.Employee.PublicId == employeeId);
        }

        if (filter.DepartmentId is { } departmentId)
        {
            rows = rows.Where(d => d.Employee.Department.PublicId == departmentId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // Contains becomes a parameterized LIKE with wildcards in the term escaped.
            var term = filter.Search.Trim();
            rows = rows.Where(d =>
                d.Employee.EmployeeCode.Contains(term)
                || d.Employee.FirstName.Contains(term)
                || d.Employee.LastName.Contains(term)
                || (d.Employee.FirstName + " " + d.Employee.LastName).Contains(term));
        }

        return rows;
    }
}
