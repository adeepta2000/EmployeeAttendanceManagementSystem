using Attendance.Application.Common.Security;
using Attendance.Application.Reporting;
using Attendance.Application.Reporting.Abstractions;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

/// <summary>
/// The reports' reads (FR-9). Each one projects straight into the rows it needs, applies the employee scope in SQL
/// (FR-8.3) and reads without tracking; a whole-company month stays a handful of set-based queries.
/// </summary>
internal sealed class ReportRepository(AttendanceDbContext db) : IReportRepository
{
    public async Task<(long Id, string Name)?> FindDepartmentAsync(Guid publicId, CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking()
            .Where(d => d.PublicId == publicId)
            .Select(d => new { d.Id, d.Name })
            .SingleOrDefaultAsync(cancellationToken);
        return department is null ? null : (department.Id, department.Name);
    }

    public async Task<long?> FindEmployeeIdAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken) =>
        await db.Employees.AsNoTracking()
            .InScope(scope)
            .Where(e => e.PublicId == publicId)
            .Select(e => (long?)e.Id)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<ReportRows<DailyRegisterRowDto>> ListDailyAsync(
        DailyFilter filter, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken)
    {
        var rows = Daily(filter, scope);
        var total = await rows.CountAsync(cancellationToken);
        var items = await Page(rows.OrderBy(d => d.AttendanceDate).ThenBy(d => d.Employee.EmployeeCode), page)
            .Select(d => new DailyRegisterRowDto(
                d.AttendanceDate,
                new ReportEmployeeDto(d.Employee.PublicId, d.Employee.EmployeeCode, d.Employee.FirstName + " " + d.Employee.LastName, d.Employee.Department.Name, d.Employee.Designation.Name),
                d.Shift == null ? null : d.Shift.Code,
                d.DayType,
                d.Status,
                d.FirstInLocal,
                d.LastOutLocal,
                d.WorkedMinutes,
                d.LateInMinutes,
                d.EarlyOutMinutes,
                d.OtMinutes,
                d.IsRegularized,
                d.HasAnomaly,
                d.AnomalyNote))
            .ToListAsync(cancellationToken);

        return new ReportRows<DailyRegisterRowDto>(total, items);
    }

    public async Task<DailyRegisterTotalsDto> SummarizeDailyAsync(DailyFilter filter, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var groups = await Daily(filter, scope)
            .GroupBy(d => d.Status)
            .Select(g => new
            {
                Status = g.Key,
                Days = g.Count(),
                Late = g.Count(d => d.LateInMinutes > 0),
                Anomalies = g.Count(d => d.HasAnomaly),
                Worked = g.Sum(d => d.WorkedMinutes),
                Ot = g.Sum(d => d.OtMinutes),
            })
            .ToListAsync(cancellationToken);

        int Count(AttendanceStatus status) => groups.Where(g => g.Status == status).Sum(g => g.Days);

        return new DailyRegisterTotalsDto(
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
            groups.Sum(g => g.Worked),
            groups.Sum(g => g.Ot));
    }

    public async Task<LateEarlyTotalsDto> SummarizeLateEarlyAsync(DailyFilter filter, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var totals = await Daily(filter, scope)
            .GroupBy(_ => 1)
            .Select(g => new LateEarlyTotalsDto(
                g.Select(d => d.EmployeeId).Distinct().Count(),
                g.Count(d => d.LateInMinutes > 0),
                g.Sum(d => d.LateInMinutes),
                g.Count(d => d.EarlyOutMinutes > 0),
                g.Sum(d => d.EarlyOutMinutes)))
            .SingleOrDefaultAsync(cancellationToken);

        return totals ?? new LateEarlyTotalsDto(0, 0, 0, 0, 0);
    }

    public async Task<ReportRows<LateEarlyRowDto>> ListLateEarlyAsync(
        DailyFilter filter, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken)
    {
        var rows = Daily(filter, scope);
        var total = await rows.CountAsync(cancellationToken);
        var items = await Page(rows.OrderBy(d => d.AttendanceDate).ThenBy(d => d.Employee.EmployeeCode), page)
            .Select(d => new LateEarlyRowDto(
                d.AttendanceDate,
                new ReportEmployeeDto(d.Employee.PublicId, d.Employee.EmployeeCode, d.Employee.FirstName + " " + d.Employee.LastName, d.Employee.Department.Name, d.Employee.Designation.Name),
                d.Shift == null ? null : d.Shift.Code,
                d.Shift == null ? null : d.Shift.StartTime,
                d.Shift == null ? null : d.Shift.EndTime,
                d.FirstInLocal,
                d.LastOutLocal,
                d.LateInMinutes,
                d.EarlyOutMinutes))
            .ToListAsync(cancellationToken);

        return new ReportRows<LateEarlyRowDto>(total, items);
    }

    public async Task<ReportRows<ReportEmployee>> ListEmployedAsync(
        DateOnly from, DateOnly to, long? departmentId, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken)
    {
        var employees = Employees(departmentId, scope)
            .Where(e => e.JoiningDate <= to && (e.SeparationDate == null || e.SeparationDate >= from));
        return await PageEmployeesAsync(employees, page, cancellationToken);
    }

    public async Task<IReadOnlyList<MusterDay>> LoadMusterDaysAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return [];
        }

        var ids = employeeIds.ToArray();
        return await db.AttendanceDaily.AsNoTracking()
            .Where(d => EF.Parameter(ids).Contains(d.EmployeeId) && d.AttendanceDate >= from && d.AttendanceDate <= to)
            .Select(d => new MusterDay(
                d.EmployeeId,
                d.AttendanceDate,
                d.Status,
                d.LateInMinutes,
                d.WorkedMinutes,
                d.OtMinutes,
                d.LeaveApplication == null
                    ? null
                    : d.LeaveApplication.Days
                        .Where(leaveDay => leaveDay.LeaveDate == d.AttendanceDate)
                        .Select(leaveDay => (LeaveDayPortion?)leaveDay.DayPortion)
                        .FirstOrDefault(),
                d.LeaveApplication == null ? null : (bool?)d.LeaveApplication.LeaveType.IsPaid))
            .ToListAsync(cancellationToken);
    }

    public async Task<ReportRows<ReportEmployee>> ListOvertimeEmployeesAsync(
        DateOnly from, DateOnly to, long? departmentId, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken)
    {
        var employees = Employees(departmentId, scope)
            .Where(e => db.OvertimeRecords.Any(r =>
                r.EmployeeId == e.Id && r.AttendanceDate >= from && r.AttendanceDate <= to && r.Status != OvertimeRecordStatus.Rejected));
        return await PageEmployeesAsync(employees, page, cancellationToken);
    }

    public async Task<IReadOnlyList<OvertimeLine>> LoadOvertimeAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return [];
        }

        var ids = employeeIds.ToArray();
        return await db.OvertimeRecords.AsNoTracking()
            .Where(r => EF.Parameter(ids).Contains(r.EmployeeId) && r.AttendanceDate >= from && r.AttendanceDate <= to)
            .Where(r => r.Status != OvertimeRecordStatus.Rejected)
            .Select(r => new OvertimeLine(
                r.EmployeeId,
                r.AttendanceDate,
                r.DayType,
                r.AppliedMultiplier,
                r.RawOtMinutes,
                r.EquivalentMinutes,
                r.Status,
                r.ExceedsDailyCap || r.ExceedsMonthlyCap,
                r.CapOverriddenAtUtc != null))
            .ToListAsync(cancellationToken);
    }

    public async Task<ReportRows<ReportEmployee>> ListLeaveEmployeesAsync(
        int year, long? employeeId, long? departmentId, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken)
    {
        var (first, last) = Year(year);
        var employees = Employees(departmentId, scope)
            .Where(e => db.LeaveBalances.Any(b => b.EmployeeId == e.Id && b.Year == year)
                || db.LeaveApplications.Any(a => a.EmployeeId == e.Id && a.FromDate <= last && a.ToDate >= first));
        if (employeeId is { } id)
        {
            employees = employees.Where(e => e.Id == id);
        }

        return await PageEmployeesAsync(employees, page, cancellationToken);
    }

    public async Task<IReadOnlyList<LeaveBalanceLine>> LoadLeaveBalancesAsync(
        IReadOnlyCollection<long> employeeIds, int year, CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return [];
        }

        var ids = employeeIds.ToArray();
        return await db.LeaveBalances.AsNoTracking()
            .Where(b => EF.Parameter(ids).Contains(b.EmployeeId) && b.Year == year)
            .Select(b => new LeaveBalanceLine(
                b.EmployeeId,
                b.LeaveType.PublicId,
                b.LeaveType.Code,
                b.LeaveType.Name,
                b.LeaveType.IsPaid,
                b.OpeningDays,
                b.CarriedForwardDays,
                b.AccruedDays,
                b.AdjustmentDays,
                b.TakenDays,
                b.PendingDays,
                b.AvailableDays))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LeaveApplicationLine>> LoadLeaveApplicationsAsync(
        IReadOnlyCollection<long> employeeIds, int year, CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return [];
        }

        var ids = employeeIds.ToArray();
        var (first, last) = Year(year);
        var applications = await db.LeaveApplications.AsNoTracking()
            .Where(a => EF.Parameter(ids).Contains(a.EmployeeId) && a.FromDate <= last && a.ToDate >= first)
            .Select(a => new
            {
                a.Id,
                a.EmployeeId,
                a.PublicId,
                LeaveTypeId = a.LeaveType.PublicId,
                a.LeaveType.Code,
                a.LeaveType.Name,
                a.LeaveType.IsPaid,
                a.AppliedAtUtc,
                a.FromDate,
                a.ToDate,
                a.Status,
            })
            .ToListAsync(cancellationToken);

        if (applications.Count == 0)
        {
            return [];
        }

        // A rejected or cancelled application's days are soft-deleted to free the dates, but still say how many it had.
        var applicationIds = applications.Select(a => a.Id).ToArray();
        var days = await db.LeaveApplicationDays.AsNoTracking()
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .Where(d => EF.Parameter(applicationIds).Contains(d.LeaveApplicationId) && d.LeaveDate >= first && d.LeaveDate <= last)
            .GroupBy(d => d.LeaveApplicationId)
            .Select(g => new { Id = g.Key, Days = g.Sum(d => d.DayPortion == LeaveDayPortion.Full ? 1m : 0.5m) })
            .ToDictionaryAsync(g => g.Id, g => g.Days, cancellationToken);

        return [.. applications.Select(a => new LeaveApplicationLine(
            a.EmployeeId, a.PublicId, a.LeaveTypeId, a.Code, a.Name, a.IsPaid, a.AppliedAtUtc, a.FromDate, a.ToDate, a.Status,
            days.GetValueOrDefault(a.Id)))];
    }

    public async Task<IReadOnlyList<AbsenteeismCount>> CountByDepartmentAndMonthAsync(
        DateOnly from, DateOnly to, long? departmentId, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var rows = db.AttendanceDaily.AsNoTracking()
            .InScope(scope)
            .Where(d => d.AttendanceDate >= from && d.AttendanceDate <= to);
        if (departmentId is { } id)
        {
            rows = rows.Where(d => d.Employee.DepartmentId == id);
        }

        return await rows
            .GroupBy(d => new { d.Employee.DepartmentId, d.AttendanceDate.Year, d.AttendanceDate.Month, d.Status })
            .Select(g => new AbsenteeismCount(g.Key.DepartmentId, g.Key.Year, g.Key.Month, g.Key.Status, g.Count()))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ReportDepartment>> ListDepartmentsAsync(long? departmentId, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var departments = db.Departments.AsNoTracking();
        if (departmentId is { } id)
        {
            departments = departments.Where(d => d.Id == id);
        }
        else
        {
            var inScope = db.Employees.InScope(scope);
            departments = departments.Where(d => inScope.Any(e => e.DepartmentId == d.Id));
        }

        return await departments
            .OrderBy(d => d.Name)
            .Select(d => new ReportDepartment(d.Id, d.PublicId, d.Code, d.Name))
            .ToListAsync(cancellationToken);
    }

    private IQueryable<AttendanceDaily> Daily(DailyFilter filter, EmployeeScope scope)
    {
        var rows = db.AttendanceDaily.AsNoTracking()
            .InScope(scope)
            .Where(d => d.AttendanceDate >= filter.FromDate && d.AttendanceDate <= filter.ToDate);

        if (filter.DepartmentId is { } departmentId)
        {
            rows = rows.Where(d => d.Employee.DepartmentId == departmentId);
        }

        if (filter.Status is { } status)
        {
            rows = rows.Where(d => d.Status == status);
        }

        return filter.Kind switch
        {
            DailyRowKind.Late => rows.Where(d => d.LateInMinutes > 0),
            DailyRowKind.Early => rows.Where(d => d.EarlyOutMinutes > 0),
            DailyRowKind.LateOrEarly => rows.Where(d => d.LateInMinutes > 0 || d.EarlyOutMinutes > 0),
            _ => rows,
        };
    }

    private IQueryable<Employee> Employees(long? departmentId, EmployeeScope scope)
    {
        var employees = db.Employees.AsNoTracking().InScope(scope);
        return departmentId is { } id ? employees.Where(e => e.DepartmentId == id) : employees;
    }

    private static async Task<ReportRows<ReportEmployee>> PageEmployeesAsync(
        IQueryable<Employee> employees, ReportPage? page, CancellationToken cancellationToken)
    {
        var total = await employees.CountAsync(cancellationToken);
        var items = await Page(employees.OrderBy(e => e.EmployeeCode), page)
            .Select(e => new ReportEmployee(
                e.Id,
                e.JoiningDate,
                e.SeparationDate,
                new ReportEmployeeDto(e.PublicId, e.EmployeeCode, e.FirstName + " " + e.LastName, e.Department.Name, e.Designation.Name)))
            .ToListAsync(cancellationToken);

        return new ReportRows<ReportEmployee>(total, items);
    }

    private static IQueryable<T> Page<T>(IOrderedQueryable<T> query, ReportPage? page) =>
        page is null ? query : query.Skip((page.Number - 1) * page.Size).Take(page.Size);

    private static (DateOnly First, DateOnly Last) Year(int year) => (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
}
