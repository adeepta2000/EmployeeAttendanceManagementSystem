using Attendance.Application.Capture.Punches;
using Attendance.Application.Capture.Regularizations;
using Attendance.Application.Common.Security;
using Attendance.Domain.Capture;
using Attendance.Domain.Organization;
using Attendance.Shared.Paging;

namespace Attendance.Application.Capture.Abstractions;

/// <summary>
/// Raw punches (FR-3.1 to FR-3.4). Append-only: there is no update or remove, and the database refuses
/// both. Reads take the caller's scope (FR-8.3), so punches of someone outside it never match.
/// </summary>
public interface IPunchLogRepository
{
    /// <summary>A punch inside <paramref name="scope"/>, with its employee. Not tracked.</summary>
    Task<PunchLog?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>One page of the punches inside <paramref name="scope"/> that match, by local time then employee code. Not tracked.</summary>
    Task<PagedResult<PunchLog>> ListAsync(ListPunchesQuery query, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>The employee's latest punch at or after <paramref name="sinceUtc"/>, with the employee loaded; null if none. Not tracked.</summary>
    Task<PunchLog?> FindLatestAsync(long employeeId, DateTime sinceUtc, CancellationToken cancellationToken);

    /// <summary>The employee by internal ID, with their work location loaded for the geofence check. Tracked.</summary>
    Task<Employee?> FindEmployeeForPunchAsync(long employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// Every employee with one of the codes, active or not and in any scope, with their employment dates.
    /// The caller applies the scope.
    /// </summary>
    Task<IReadOnlyList<PunchImportEmployee>> FindImportEmployeesAsync(IReadOnlyCollection<string> employeeCodes, CancellationToken cancellationToken);

    /// <summary>
    /// The candidate (employee, external reference) pairs that are already stored, in one query however
    /// many there are.
    /// </summary>
    Task<IReadOnlySet<(long EmployeeId, string ExternalRef)>> FindExistingExternalRefsAsync(
        IReadOnlyCollection<(long EmployeeId, string ExternalRef)> candidates,
        CancellationToken cancellationToken);

    void Add(PunchLog punch);

    void AddRange(IEnumerable<PunchLog> punches);
}

/// <summary>An employee named in a device export, with what the import checks about them.</summary>
public sealed record PunchImportEmployee(long Id, string EmployeeCode, string FullName, DateOnly JoiningDate, DateOnly? SeparationDate);

/// <summary>
/// Regularization requests (FR-3.5). Every lookup by PublicId takes the caller's scope (FR-8.3) and applies
/// it to the request's employee, so a request of someone outside the scope reads as not found.
/// </summary>
public interface IRegularizationRepository
{
    /// <summary>A request inside <paramref name="scope"/>, with its employee and approver. Tracked.</summary>
    Task<AttendanceRegularization?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>One page of the requests inside <paramref name="scope"/> that match, newest attendance date first. Not tracked.</summary>
    Task<PagedResult<AttendanceRegularization>> ListAsync(
        ListRegularizationsQuery query, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>True when the employee already has a pending request for the date, other than <paramref name="exceptId"/>.</summary>
    Task<bool> PendingExistsAsync(long employeeId, DateOnly attendanceDate, long? exceptId, CancellationToken cancellationToken);

    /// <summary>The employee by internal ID, active or not. Tracked.</summary>
    Task<Employee?> FindEmployeeAsync(long employeeId, CancellationToken cancellationToken);

    void Add(AttendanceRegularization regularization);
}
