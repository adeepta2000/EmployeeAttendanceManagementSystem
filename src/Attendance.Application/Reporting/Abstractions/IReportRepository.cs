using Attendance.Application.Common.Security;
using Attendance.Domain.Leave;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;

namespace Attendance.Application.Reporting.Abstractions;

/// <summary>
/// The reads behind the reports (FR-9). Every method applies the employee scope inside its SQL (FR-8.3) and reads
/// without tracking. A null <see cref="ReportPage"/> means every row (exports).
/// </summary>
public interface IReportRepository
{
    /// <summary>The department's internal ID and name, or null if there is no such department.</summary>
    Task<(long Id, string Name)?> FindDepartmentAsync(Guid publicId, CancellationToken cancellationToken);

    /// <summary>The internal ID of an employee in scope, active or not; null outside the scope or unknown.</summary>
    Task<long?> FindEmployeeIdAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>Processed employee-days of the filter, by date then employee code.</summary>
    Task<ReportRows<DailyRegisterRowDto>> ListDailyAsync(DailyFilter filter, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken);

    /// <summary>Totals of every processed employee-day of the filter.</summary>
    Task<DailyRegisterTotalsDto> SummarizeDailyAsync(DailyFilter filter, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>Totals for the late/early report over every row of the filter.</summary>
    Task<LateEarlyTotalsDto> SummarizeLateEarlyAsync(DailyFilter filter, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>Late or early employee-days of the filter, with the shift's times, by date then employee code.</summary>
    Task<ReportRows<LateEarlyRowDto>> ListLateEarlyAsync(DailyFilter filter, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken);

    /// <summary>Employees in scope employed at some point of the range (active or not), by code.</summary>
    Task<ReportRows<ReportEmployee>> ListEmployedAsync(
        DateOnly from, DateOnly to, long? departmentId, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken);

    /// <summary>The processed days of these employees in the range.</summary>
    Task<IReadOnlyList<MusterDay>> LoadMusterDaysAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Employees in scope with live, non-rejected OT records in the range, by code.</summary>
    Task<ReportRows<ReportEmployee>> ListOvertimeEmployeesAsync(
        DateOnly from, DateOnly to, long? departmentId, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken);

    /// <summary>The live, non-rejected OT records of these employees in the range.</summary>
    Task<IReadOnlyList<OvertimeLine>> LoadOvertimeAsync(
        IReadOnlyCollection<long> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Employees in scope with a leave balance or an application in the year, by code.</summary>
    Task<ReportRows<ReportEmployee>> ListLeaveEmployeesAsync(
        int year, long? employeeId, long? departmentId, EmployeeScope scope, ReportPage? page, CancellationToken cancellationToken);

    Task<IReadOnlyList<LeaveBalanceLine>> LoadLeaveBalancesAsync(IReadOnlyCollection<long> employeeIds, int year, CancellationToken cancellationToken);

    /// <summary>Every application of these employees with a day in the year, in any status, with the days that fall in it.</summary>
    Task<IReadOnlyList<LeaveApplicationLine>> LoadLeaveApplicationsAsync(
        IReadOnlyCollection<long> employeeIds, int year, CancellationToken cancellationToken);

    /// <summary>Processed days of the range counted by the employee's current department, month and status.</summary>
    Task<IReadOnlyList<AbsenteeismCount>> CountByDepartmentAndMonthAsync(
        DateOnly from, DateOnly to, long? departmentId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>The departments with an employee in scope (or just the one asked for), by name.</summary>
    Task<IReadOnlyList<ReportDepartment>> ListDepartmentsAsync(long? departmentId, EmployeeScope scope, CancellationToken cancellationToken);
}

/// <param name="Number">1-based.</param>
public sealed record ReportPage(int Number, int Size)
{
    public static ReportPage? Of(IPagedReportQuery query, bool all) => all ? null : new ReportPage(query.Page, query.PageSize);
}

public sealed record ReportRows<T>(int Total, IReadOnlyList<T> Rows);

/// <param name="Kind">Which days count; <see cref="DailyRowKind.All"/> for the register.</param>
public sealed record DailyFilter(DateOnly FromDate, DateOnly ToDate, long? DepartmentId, AttendanceStatus? Status, DailyRowKind Kind);

public enum DailyRowKind
{
    All,
    LateOrEarly,
    Late,
    Early,
}

/// <summary>An employee row of a report, with the internal ID for joins; <see cref="Dto"/> is what leaves the server.</summary>
public sealed record ReportEmployee(long Id, DateOnly JoiningDate, DateOnly? SeparationDate, ReportEmployeeDto Dto);

/// <param name="Leave">The approved leave's portion of the date; null without leave.</param>
/// <param name="LeaveIsPaid">The leave type's IsPaid for an OnLeave day (or a day with half-day leave); null without leave.</param>
public sealed record MusterDay(
    long EmployeeId,
    DateOnly Date,
    AttendanceStatus Status,
    int LateInMinutes,
    int WorkedMinutes,
    int OtMinutes,
    LeaveDayPortion? Leave,
    bool? LeaveIsPaid);

public sealed record OvertimeLine(
    long EmployeeId,
    DateOnly Date,
    DayType DayType,
    decimal Multiplier,
    int RawMinutes,
    int EquivalentMinutes,
    OvertimeRecordStatus Status,
    bool ExceedsCap,
    bool CapOverridden);

public sealed record LeaveBalanceLine(
    long EmployeeId,
    Guid LeaveTypeId,
    string Code,
    string Name,
    bool IsPaid,
    decimal Opening,
    decimal CarriedForward,
    decimal Accrued,
    decimal Adjustment,
    decimal Taken,
    decimal Pending,
    decimal Available);

/// <param name="DaysInYear">The application's days dated in the year (half days ½), removed day rows included.</param>
public sealed record LeaveApplicationLine(
    long EmployeeId,
    Guid ApplicationId,
    Guid LeaveTypeId,
    string LeaveTypeCode,
    string LeaveTypeName,
    bool LeaveTypeIsPaid,
    DateTime AppliedAtUtc,
    DateOnly FromDate,
    DateOnly ToDate,
    LeaveApplicationStatus Status,
    decimal DaysInYear);

public sealed record AbsenteeismCount(long DepartmentId, int Year, int Month, AttendanceStatus Status, int Days);

public sealed record ReportDepartment(long Id, Guid PublicId, string Code, string Name);
