using Attendance.Application.Reporting;
using Attendance.Domain.Processing;
using Attendance.Domain.Reporting;

namespace Attendance.Api.Contracts.Reporting;

// The reports' filters (FR-9.1 to FR-9.6). The on-screen report reads them from the query string, with paging;
// the export (FR-9.7) takes the same filters as a JSON body, plus the format, and every row.

/// <param name="FromDate">First Asia/Dhaka date, inclusive.</param>
/// <param name="ToDate">Last date, inclusive; at most 31 days after the first.</param>
/// <param name="DepartmentId">PublicId of a department: its own employees.</param>
/// <param name="Status">Only days with this status.</param>
public sealed record DailyRegisterReportRequest(
    DateOnly FromDate, DateOnly ToDate, Guid? DepartmentId, AttendanceStatus? Status,
    int Page = 1, int PageSize = ReportLimits.DefaultPageSize)
{
    public DailyRegisterReportQuery ToQuery() => new(FromDate, ToDate, DepartmentId, Status, Page, PageSize);
}

/// <inheritdoc cref="DailyRegisterReportRequest" />
public sealed record DailyRegisterExportRequest(DateOnly FromDate, DateOnly ToDate, Guid? DepartmentId, AttendanceStatus? Status, ReportFormat Format)
{
    public DailyRegisterReportQuery ToQuery() => new(FromDate, ToDate, DepartmentId, Status);
}

/// <param name="Month">1 to 12.</param>
public sealed record MonthReportRequest(int Year, int Month, Guid? DepartmentId, int Page = 1, int PageSize = ReportLimits.DefaultPageSize)
{
    public MusterRollReportQuery ToMusterRollQuery() => new(Year, Month, DepartmentId, Page, PageSize);

    public OvertimeSummaryReportQuery ToOvertimeQuery() => new(Year, Month, DepartmentId, Page, PageSize);
}

/// <inheritdoc cref="MonthReportRequest" />
public sealed record MonthExportRequest(int Year, int Month, Guid? DepartmentId, ReportFormat Format)
{
    public MusterRollReportQuery ToMusterRollQuery() => new(Year, Month, DepartmentId);

    public OvertimeSummaryReportQuery ToOvertimeQuery() => new(Year, Month, DepartmentId);
}

/// <param name="ToDate">At most 92 days after <paramref name="FromDate"/>.</param>
/// <param name="Kind">Both (default), Late or Early.</param>
public sealed record LateEarlyReportRequest(
    DateOnly FromDate, DateOnly ToDate, Guid? DepartmentId, LateEarlyKind Kind = LateEarlyKind.Both,
    int Page = 1, int PageSize = ReportLimits.DefaultPageSize)
{
    public LateEarlyReportQuery ToQuery() => new(FromDate, ToDate, DepartmentId, Kind, Page, PageSize);
}

/// <inheritdoc cref="LateEarlyReportRequest" />
public sealed record LateEarlyExportRequest(DateOnly FromDate, DateOnly ToDate, Guid? DepartmentId, ReportFormat Format, LateEarlyKind Kind = LateEarlyKind.Both)
{
    public LateEarlyReportQuery ToQuery() => new(FromDate, ToDate, DepartmentId, Kind);
}

/// <param name="EmployeeId">PublicId of one employee in your scope; omit for everyone with leave in the year.</param>
/// <param name="PageSize">Employees per page.</param>
public sealed record LeaveLedgerReportRequest(
    int Year, Guid? EmployeeId, Guid? DepartmentId, int Page = 1, int PageSize = ReportLimits.DefaultPageSize)
{
    public LeaveLedgerReportQuery ToQuery() => new(Year, EmployeeId, DepartmentId, Page, PageSize);
}

/// <inheritdoc cref="LeaveLedgerReportRequest" />
public sealed record LeaveLedgerExportRequest(int Year, Guid? EmployeeId, Guid? DepartmentId, ReportFormat Format)
{
    public LeaveLedgerReportQuery ToQuery() => new(Year, EmployeeId, DepartmentId);
}

/// <param name="ToDate">At most 366 days after <paramref name="FromDate"/>; each month the range touches is a point.</param>
public sealed record AbsenteeismReportRequest(DateOnly FromDate, DateOnly ToDate, Guid? DepartmentId)
{
    public AbsenteeismReportQuery ToQuery() => new(FromDate, ToDate, DepartmentId);
}

/// <inheritdoc cref="AbsenteeismReportRequest" />
public sealed record AbsenteeismExportRequest(DateOnly FromDate, DateOnly ToDate, Guid? DepartmentId, ReportFormat Format)
{
    public AbsenteeismReportQuery ToQuery() => new(FromDate, ToDate, DepartmentId);
}

public sealed record ReportExportListRequest(int Page = 1, int PageSize = 20);

/// <summary>Unlocking a month (FR-10.2).</summary>
/// <param name="Reason">Why, in words: written to the audit log. Required.</param>
public sealed record UnlockPeriodRequest(string Reason)
{
    public override string ToString() => nameof(UnlockPeriodRequest);
}

public sealed record NotificationListRequest(bool UnreadOnly = false, int Page = 1, int PageSize = 20);
