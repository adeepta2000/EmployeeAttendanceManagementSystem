using Attendance.Application.Common.Security;
using Attendance.Application.Dashboards;
using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Overtime;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

/// <summary>
/// The dashboards' reads. Every query is grouped or narrow and has an index to seek on (see each), and the scope is
/// applied in SQL as one JSON parameter, so the dashboard costs the same handful of queries for 20 or 2,000 people.
/// </summary>
internal sealed class DashboardRepository(AttendanceDbContext db) : IDashboardRepository
{
    public async Task<IReadOnlyList<DashboardEmployee>> ListEmployeesAsync(
        EmployeeScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await db.Employees.AsNoTracking()
            .InScope(scope)
            .Where(e => e.JoiningDate <= to && (e.SeparationDate == null || e.SeparationDate >= from))
            .Select(e => new DashboardEmployee(e.Id, e.DepartmentId, e.JoiningDate, e.SeparationDate, e.IsActive))
            .ToListAsync(cancellationToken);

    // IX_AttendanceDaily_Date_Status covers the row columns; the department comes from the employee's clustered key.
    public async Task<IReadOnlyList<DailyStatusCount>> CountDailyAsync(
        EmployeeScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await db.AttendanceDaily.AsNoTracking()
            .InScope(scope)
            .Where(d => d.AttendanceDate >= from && d.AttendanceDate <= to)
            .GroupBy(d => new { d.AttendanceDate, d.Employee.DepartmentId, d.Status })
            .Select(g => new DailyStatusCount(
                g.Key.AttendanceDate,
                g.Key.DepartmentId,
                g.Key.Status,
                g.Count(),
                g.Count(d => d.LateInMinutes > 0),
                g.Count(d => d.HasAnomaly)))
            .ToListAsync(cancellationToken);

    // Company-wide: IX_PunchLogs_PunchTimeLocal (covering). A team: the (EmployeeId, PunchTimeLocal) index per member.
    public async Task<IReadOnlyList<DashboardPunch>> ListPunchesAsync(
        EmployeeScope scope, DateTime fromLocal, DateTime toLocal, CancellationToken cancellationToken) =>
        await db.PunchLogs.AsNoTracking()
            .InScope(scope)
            .Where(p => p.PunchTimeLocal >= fromLocal && p.PunchTimeLocal <= toLocal)
            .Select(p => new DashboardPunch(p.EmployeeId, p.PunchTimeLocal, p.PunchType))
            .ToListAsync(cancellationToken);

    // IX_LeaveApplicationDays_LeaveDate (filtered on live days, covering), then each application's status by key.
    public async Task<IReadOnlyList<DashboardLeaveDay>> ListApprovedLeaveAsync(EmployeeScope scope, DateOnly date, CancellationToken cancellationToken)
    {
        var days = db.LeaveApplicationDays.AsNoTracking()
            .Where(d => d.LeaveDate == date && d.LeaveApplication.Status == LeaveApplicationStatus.Approved);
        if (!scope.IsCompanyWide)
        {
            var ids = scope.EmployeeIds.ToArray();
            days = days.Where(d => EF.Parameter(ids).Contains(d.EmployeeId));
        }

        return await days.Select(d => new DashboardLeaveDay(d.EmployeeId, d.DayPortion)).ToListAsync(cancellationToken);
    }

    public async Task<DashboardPendingCounts> CountPendingAsync(EmployeeScope scope, DateOnly overtimeFrom, CancellationToken cancellationToken)
    {
        var ids = scope.EmployeeIds.ToArray();

        // IX_LeaveApplications_Status (covering EmployeeId): two short seeks.
        var leave = db.LeaveApplications.AsNoTracking()
            .Where(a => a.Status == LeaveApplicationStatus.Pending || a.Status == LeaveApplicationStatus.ManagerApproved);

        // The filtered pending index (Status = Pending, live) holds exactly these rows.
        var regularizations = db.AttendanceRegularizations.AsNoTracking().Where(r => r.Status == RegularizationStatus.Pending);

        // IX_OvertimeRecords_Date_Status (covering the flags): a range of recent months, both counts in one pass.
        var overtime = db.OvertimeRecords.AsNoTracking()
            .Where(r => r.AttendanceDate >= overtimeFrom && r.Status != OvertimeRecordStatus.Rejected);

        // Filters added only for a restricted scope, so the company query has no OR on a parameter to spoil its plan.
        if (!scope.IsCompanyWide)
        {
            leave = leave.Where(a => EF.Parameter(ids).Contains(a.EmployeeId));
            regularizations = regularizations.Where(r => EF.Parameter(ids).Contains(r.EmployeeId));
            overtime = overtime.Where(r => EF.Parameter(ids).Contains(r.EmployeeId));
        }

        var overtimeCounts = await overtime
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Pending = g.Count(r => r.Status == OvertimeRecordStatus.Pending),
                Breaches = g.Count(r => (r.ExceedsDailyCap || r.ExceedsMonthlyCap) && r.CapOverriddenAtUtc == null),
            })
            .SingleOrDefaultAsync(cancellationToken);

        return new DashboardPendingCounts(
            await leave.CountAsync(cancellationToken),
            await regularizations.CountAsync(cancellationToken),
            overtimeCounts?.Pending ?? 0,
            overtimeCounts?.Breaches ?? 0);
    }

    public async Task<IReadOnlyList<DashboardDepartment>> FindDepartmentsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var keys = ids.ToArray();
        return await db.Departments.AsNoTracking()
            .Where(d => EF.Parameter(keys).Contains(d.Id))
            .Select(d => new DashboardDepartment(d.Id, d.PublicId, d.Code, d.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<long>> FindDirectReportIdsAsync(long managerEmployeeId, CancellationToken cancellationToken) =>
        await db.Employees.AsNoTracking()
            .Where(e => e.ReportingManagerId == managerEmployeeId)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DashboardEmployeeName>> FindEmployeeNamesAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var wanted = ids.ToArray();
        return await db.Employees.AsNoTracking()
            .Where(e => EF.Parameter(wanted).Contains(e.Id))
            .Select(e => new DashboardEmployeeName(e.Id, e.PublicId, e.EmployeeCode, e.FirstName + " " + e.LastName, e.Department.Name))
            .ToListAsync(cancellationToken);
    }
}
