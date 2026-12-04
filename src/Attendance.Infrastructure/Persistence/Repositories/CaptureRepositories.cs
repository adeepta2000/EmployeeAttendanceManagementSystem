using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Capture.Punches;
using Attendance.Application.Capture.Regularizations;
using Attendance.Application.Common.Security;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using Attendance.Shared.Paging;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class PunchLogRepository(AttendanceDbContext db) : IPunchLogRepository
{
    public Task<PunchLog?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken) =>
        db.PunchLogs.AsNoTracking()
            .Include(p => p.Employee)
            .InScope(scope)
            .SingleOrDefaultAsync(p => p.PublicId == publicId, cancellationToken);

    public async Task<PagedResult<PunchLog>> ListAsync(ListPunchesQuery query, EmployeeScope scope, CancellationToken cancellationToken)
    {
        // Local date-times on both ends, so the range is a seek on IX_PunchLogs_Employee_Time per employee.
        var from = query.FromDate.ToDateTime(TimeOnly.MinValue);
        var toExclusive = query.ToDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var punches = db.PunchLogs.AsNoTracking()
            .InScope(scope)
            .Where(p => p.PunchTimeLocal >= from && p.PunchTimeLocal < toExclusive);

        if (query.EmployeeId is { } employeeId)
        {
            punches = punches.Where(p => p.Employee.PublicId == employeeId);
        }

        var totalCount = await punches.CountAsync(cancellationToken);
        var items = await punches
            .Include(p => p.Employee)
            .OrderBy(p => p.PunchTimeLocal)
            .ThenBy(p => p.Employee.EmployeeCode)
            .ThenBy(p => p.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<PunchLog>(items, query.Page, query.PageSize, totalCount);
    }

    public Task<PunchLog?> FindLatestAsync(long employeeId, DateTime sinceUtc, CancellationToken cancellationToken)
    {
        // By local time, a seek on IX_PunchLogs_Employee_Time; Asia/Dhaka has no DST, so the order is the same.
        var sinceLocal = BusinessTime.ToLocal(sinceUtc);
        return db.PunchLogs.AsNoTracking()
            .Include(p => p.Employee)
            .Where(p => p.EmployeeId == employeeId && p.PunchTimeLocal >= sinceLocal)
            .OrderByDescending(p => p.PunchTimeLocal)
            .ThenByDescending(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Employee?> FindEmployeeForPunchAsync(long employeeId, CancellationToken cancellationToken) =>
        db.Employees
            .Include(e => e.WorkLocation)
            .SingleOrDefaultAsync(e => e.Id == employeeId, cancellationToken);

    public async Task<IReadOnlyList<PunchImportEmployee>> FindImportEmployeesAsync(
        IReadOnlyCollection<string> employeeCodes, CancellationToken cancellationToken)
    {
        if (employeeCodes.Count == 0)
        {
            return [];
        }

        // One JSON parameter rather than one SQL parameter per code: an export can name thousands.
        var codes = employeeCodes.ToArray();
        return await db.Employees
            .Where(e => EF.Parameter(codes).Contains(e.EmployeeCode))
            .Select(e => new PunchImportEmployee(e.Id, e.EmployeeCode, e.FirstName + " " + e.LastName, e.JoiningDate, e.SeparationDate))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlySet<(long EmployeeId, string ExternalRef)>> FindExistingExternalRefsAsync(
        IReadOnlyCollection<(long EmployeeId, string ExternalRef)> candidates,
        CancellationToken cancellationToken)
    {
        if (candidates.Count == 0)
        {
            return new HashSet<(long, string)>();
        }

        // Two JSON parameters narrow the rows on the (EmployeeId, ExternalRef) index; the exact pairs are
        // then matched here. Compared as SQL Server does (case-insensitive collation), so the set matches
        // what the unique index would refuse.
        var employeeIds = candidates.Select(c => c.EmployeeId).Distinct().ToArray();
        var refs = candidates.Select(c => c.ExternalRef).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var stored = await db.PunchLogs
            .Where(p => p.ExternalRef != null
                && EF.Parameter(employeeIds).Contains(p.EmployeeId)
                && EF.Parameter(refs).Contains(p.ExternalRef))
            .Select(p => new { p.EmployeeId, ExternalRef = p.ExternalRef! })
            .ToListAsync(cancellationToken);

        var storedPairs = stored.Select(s => (s.EmployeeId, s.ExternalRef.ToUpperInvariant())).ToHashSet();
        return candidates
            .Where(c => storedPairs.Contains((c.EmployeeId, c.ExternalRef.ToUpperInvariant())))
            .ToHashSet();
    }

    public void Add(PunchLog punch) => db.PunchLogs.Add(punch);

    public void AddRange(IEnumerable<PunchLog> punches) => db.PunchLogs.AddRange(punches);
}

internal sealed class RegularizationRepository(AttendanceDbContext db) : IRegularizationRepository
{
    public Task<AttendanceRegularization?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken) =>
        db.AttendanceRegularizations
            .Include(r => r.Employee)
            .Include(r => r.Approver)
            .InScope(scope)
            .SingleOrDefaultAsync(r => r.PublicId == publicId, cancellationToken);

    public async Task<PagedResult<AttendanceRegularization>> ListAsync(
        ListRegularizationsQuery query, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var regularizations = db.AttendanceRegularizations.AsNoTracking().InScope(scope);

        if (query.EmployeeId is { } employeeId)
        {
            regularizations = regularizations.Where(r => r.Employee.PublicId == employeeId);
        }

        if (query.Status is { } status)
        {
            regularizations = regularizations.Where(r => r.Status == status);
        }

        if (query.FromDate is { } from)
        {
            regularizations = regularizations.Where(r => r.AttendanceDate >= from);
        }

        if (query.ToDate is { } to)
        {
            regularizations = regularizations.Where(r => r.AttendanceDate <= to);
        }

        var totalCount = await regularizations.CountAsync(cancellationToken);
        var items = await regularizations
            .Include(r => r.Employee)
            .Include(r => r.Approver)
            .OrderByDescending(r => r.AttendanceDate)
            .ThenBy(r => r.Employee.EmployeeCode)
            .ThenByDescending(r => r.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<AttendanceRegularization>(items, query.Page, query.PageSize, totalCount);
    }

    public Task<bool> PendingExistsAsync(long employeeId, DateOnly attendanceDate, long? exceptId, CancellationToken cancellationToken) =>
        db.AttendanceRegularizations.AnyAsync(
            r => r.EmployeeId == employeeId
                && r.AttendanceDate == attendanceDate
                && r.Status == RegularizationStatus.Pending
                && (exceptId == null || r.Id != exceptId),
            cancellationToken);

    public Task<Employee?> FindEmployeeAsync(long employeeId, CancellationToken cancellationToken) =>
        db.Employees.SingleOrDefaultAsync(e => e.Id == employeeId, cancellationToken);

    public void Add(AttendanceRegularization regularization) => db.AttendanceRegularizations.Add(regularization);
}
