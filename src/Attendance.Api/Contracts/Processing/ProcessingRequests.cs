using Attendance.Application.Processing;
using Attendance.Application.Processing.Daily;
using Attendance.Domain.Processing;

namespace Attendance.Api.Contracts.Processing;

/// <summary>A manual processing run (FR-4.4), or its preview. Omit both filters to process everyone in your scope.</summary>
/// <param name="FromDate">First Asia/Dhaka date, inclusive.</param>
/// <param name="ToDate">Last date, inclusive: today at the latest, and at most 92 days after the first.</param>
/// <param name="DepartmentId">PublicId of a department: only its employees.</param>
/// <param name="EmployeeIds">PublicIds of up to 100 employees. Not together with <paramref name="DepartmentId"/>.</param>
public sealed record ProcessAttendanceRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? DepartmentId,
    IReadOnlyList<Guid>? EmployeeIds)
{
    public QueueAttendanceProcessingCommand ToCommand() => new(FromDate, ToDate, DepartmentId, EmployeeIds);

    public PreviewAttendanceProcessingQuery ToPreviewQuery() => new(FromDate, ToDate, DepartmentId, EmployeeIds);
}

public sealed record ProcessingRunListRequest(int Page = 1, int PageSize = ListProcessingRunsQuery.DefaultPageSize)
{
    public ListProcessingRunsQuery ToQuery() => new(Page, PageSize);
}

/// <summary>The daily register's filters (screen 19). Dates are Asia/Dhaka, at most 92 of them.</summary>
/// <param name="EmployeeId">PublicId of one employee in your scope.</param>
/// <param name="DepartmentId">PublicId of a department: its own employees.</param>
/// <param name="Search">Part of an employee code or name.</param>
/// <param name="Status">Only days with this status.</param>
/// <param name="Late">Only days with late-in minutes.</param>
/// <param name="Anomaly">Only days with an anomaly.</param>
public sealed record AttendanceDailyListRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? EmployeeId,
    Guid? DepartmentId,
    string? Search,
    AttendanceStatus? Status,
    bool Late = false,
    bool Anomaly = false,
    int Page = 1,
    int PageSize = ListAttendanceDailyQuery.DefaultPageSize)
{
    public ListAttendanceDailyQuery ToQuery() =>
        new(new AttendanceDailyFilter(FromDate, ToDate, EmployeeId, DepartmentId, Search), Status, Late, Anomaly, Page, PageSize);
}

/// <inheritdoc cref="AttendanceDailyListRequest" />
public sealed record AttendanceDailySummaryRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? EmployeeId,
    Guid? DepartmentId,
    string? Search)
{
    public GetAttendanceDailySummaryQuery ToQuery() =>
        new(new AttendanceDailyFilter(FromDate, ToDate, EmployeeId, DepartmentId, Search));
}

/// <param name="EmployeeId">PublicId of an employee in your scope.</param>
public sealed record AttendanceDayRequest(Guid EmployeeId, DateOnly Date)
{
    public GetAttendanceDayQuery ToQuery() => new(EmployeeId, Date);
}
