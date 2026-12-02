using Attendance.Application.Common.Security;
using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Paging;

namespace Attendance.Application.Processing.Abstractions;

/// <summary>Loads what attendance processing needs and stores its output (spec §2.7), set-based per batch of employees.</summary>
public interface IAttendanceProcessingRepository
{
    /// <summary>
    /// The employees employed at some point from <paramref name="from"/> to <paramref name="to"/> (joined by the
    /// end, not separated before the start), active or not, ordered by internal ID. Null
    /// <paramref name="employeeIds"/> means every employee.
    /// </summary>
    Task<IReadOnlyList<ProcessingEmployee>> FindEmployeesAsync(
        IReadOnlyCollection<long>? employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The raw punches of these employees from <paramref name="fromLocal"/> (inclusive) to <paramref name="toLocal"/> (exclusive), by local time. Not tracked.</summary>
    Task<IReadOnlyList<ProcessingPunch>> LoadPunchesAsync(
        IReadOnlyCollection<long> employeeIds, DateTime fromLocal, DateTime toLocal, CancellationToken cancellationToken);

    /// <summary>The approved regularizations of these employees for dates in the range. Tracked, so processing can mark them applied.</summary>
    Task<IReadOnlyList<AttendanceRegularization>> LoadApprovedRegularizationsAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// The days of finally approved leave of these employees in the range (FR-6.6): at most one per employee and
    /// date, since a live leave day is unique. Not tracked.
    /// </summary>
    Task<IReadOnlyList<ProcessingLeaveDay>> LoadApprovedLeaveDaysAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The processed rows of these employees in the range, removed ones included. Tracked.</summary>
    Task<IReadOnlyList<AttendanceDaily>> LoadDailyAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// The internal IDs of the employees with these PublicIds, active or not, inside <paramref name="scope"/>.
    /// Null when one of the PublicIds is unknown or outside the scope.
    /// </summary>
    Task<IReadOnlyList<long>?> ResolveEmployeeIdsAsync(
        IReadOnlyCollection<Guid> publicIds, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// The department's internal ID and the internal IDs of every one of its employees, active or not, inside
    /// <paramref name="scope"/>; null if the department doesn't exist.
    /// </summary>
    Task<DepartmentEmployees?> FindDepartmentEmployeeIdsAsync(
        Guid departmentId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>The live processed rows of these employees (null: everyone) from <paramref name="from"/> to <paramref name="to"/>.</summary>
    Task<int> CountDailyAsync(IReadOnlyCollection<long>? employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The OT authorizations in force for these employees on dates in the range (FR-5.5). Not tracked.</summary>
    Task<IReadOnlyList<ProcessingOvertimeAuthorization>> LoadOvertimeAuthorizationsAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// The OT records of these employees in the range, removed ones included. Tracked. Processing asks for whole
    /// months, so it can apply the monthly cap across them.
    /// </summary>
    Task<IReadOnlyList<OvertimeRecord>> LoadOvertimeRecordsAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    void Add(AttendanceDaily daily);

    void Add(OvertimeRecord record);
}

/// <summary>An OT authorization in force, as processing loads it: at most one per employee and date.</summary>
public sealed record ProcessingOvertimeAuthorization(long EmployeeId, DateOnly Date, int AuthorizedMinutes);

/// <summary>An employee to process, with what decides which of their dates are processed.</summary>
public sealed record ProcessingEmployee(long Id, long DepartmentId, DateOnly JoiningDate, DateOnly? SeparationDate)
{
    /// <summary>Joined on or before the date and not separated before it.</summary>
    public bool IsEmployedOn(DateOnly date) => date >= JoiningDate && (SeparationDate is not { } separated || date <= separated);

    /// <summary>How many dates from <paramref name="from"/> to <paramref name="to"/> they are employed on.</summary>
    public int EmployedDays(DateOnly from, DateOnly to)
    {
        var first = JoiningDate > from ? JoiningDate : from;
        var last = SeparationDate is { } separated && separated < to ? separated : to;
        return last < first ? 0 : last.DayNumber - first.DayNumber + 1;
    }
}

public sealed record DepartmentEmployees(long DepartmentId, IReadOnlyList<long> EmployeeIds);

/// <summary>Manual processing runs (<see cref="ProcessingRun"/>).</summary>
public interface IProcessingRunRepository
{
    /// <summary>Tracked, for the job to report progress.</summary>
    Task<ProcessingRun?> FindAsync(long id, CancellationToken cancellationToken);

    /// <summary>
    /// A run with its department, employee and requester's employee loaded; when <paramref name="requestedByUserId"/>
    /// is set, only a run that user asked for. Not tracked.
    /// </summary>
    Task<ProcessingRun?> FindAsync(Guid publicId, long? requestedByUserId, CancellationToken cancellationToken);

    /// <summary>The newest runs first, as <see cref="FindAsync(Guid, long?, CancellationToken)"/> loads them.</summary>
    Task<PagedResult<ProcessingRun>> ListAsync(long? requestedByUserId, int page, int pageSize, CancellationToken cancellationToken);

    void Add(ProcessingRun run);
}

/// <summary>A day of approved leave as processing loads it.</summary>
public sealed record ProcessingLeaveDay(long EmployeeId, DateOnly Date, LeaveDayPortion Portion, long LeaveApplicationId);

/// <summary>A raw punch as processing loads it.</summary>
public sealed record ProcessingPunch(long EmployeeId, DateTime TimeLocal, PunchType Type);

/// <summary>
/// Runs attendance processing in the background (FR-4.4): a manual run, a nightly run, or a recalculation after
/// an input changed. Durable and retried, unlike <c>IBackgroundWorkQueue</c>.
/// </summary>
public interface IAttendanceProcessingQueue
{
    /// <summary>Queues the run and returns the background job's ID.</summary>
    string Enqueue(AttendanceProcessingRequest request);
}

/// <param name="EmployeeIds">Internal IDs; null for every employee.</param>
/// <param name="ProcessedBy">Stored as AttendanceDaily.ProcessedBy: <c>system</c> or the requesting user's PublicId.</param>
/// <param name="Reason">Why the run was queued, for logs and the job dashboard. Never personal data.</param>
/// <param name="RunId">Internal ID of the <see cref="ProcessingRun"/> a manual run reports to.</param>
public sealed record AttendanceProcessingRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    IReadOnlyList<long>? EmployeeIds,
    string ProcessedBy,
    string Reason,
    long? RunId = null);

/// <summary>Reads of processed attendance (screens 5, 7, 19), applying the caller's scope in SQL (FR-8.3).</summary>
public interface IAttendanceDailyRepository
{
    /// <summary>A page of the matching live rows, newest date first then by employee code, with employee, department and shift loaded. Not tracked.</summary>
    Task<PagedResult<AttendanceDaily>> ListAsync(
        Daily.ListAttendanceDailyQuery query, EmployeeScope scope, CancellationToken cancellationToken);

    Task<Daily.AttendanceDailySummaryDto> SummarizeAsync(
        Daily.AttendanceDailyFilter filter, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>The live row of the employee-date, loaded as <see cref="ListAsync"/> loads it. Not tracked.</summary>
    Task<AttendanceDaily?> FindAsync(long employeeId, DateOnly date, CancellationToken cancellationToken);

    /// <summary>The employee's raw punches from <paramref name="fromLocal"/> (inclusive) to <paramref name="toLocal"/> (exclusive), by time, with the employee loaded. Not tracked.</summary>
    Task<IReadOnlyList<PunchLog>> ListPunchesAsync(long employeeId, DateTime fromLocal, DateTime toLocal, CancellationToken cancellationToken);

    /// <summary>The employee's regularization requests for the date, newest first, with employee and approver loaded. Not tracked.</summary>
    Task<IReadOnlyList<AttendanceRegularization>> ListRegularizationsAsync(long employeeId, DateOnly date, CancellationToken cancellationToken);
}
