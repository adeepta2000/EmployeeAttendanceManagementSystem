using Attendance.Domain.Leave;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;

namespace Attendance.Application.Reporting;

// The typed results of the six reports (FR-9.1 to FR-9.6). Every one is built inside the caller's data scope
// (FR-8.3): an employee outside it never appears, not even in a total.

/// <summary>An employee as a report row shows them. The PublicId identifies them; internal IDs never leave the server.</summary>
public sealed record ReportEmployeeDto(Guid EmployeeId, string EmployeeCode, string Name, string Department, string Designation);

/// <summary>One page of a report's rows. Exports ask for every row at once.</summary>
/// <param name="TotalRows">Rows across every page.</param>
public sealed record ReportPageInfo(int TotalRows, int Page, int PageSize);

// FR-9.1 Daily Attendance Register

public sealed record DailyRegisterRowDto(
    DateOnly Date,
    ReportEmployeeDto Employee,
    string? ShiftCode,
    DayType DayType,
    AttendanceStatus Status,
    DateTime? FirstInLocal,
    DateTime? LastOutLocal,
    int WorkedMinutes,
    int LateInMinutes,
    int EarlyOutMinutes,
    int OtMinutes,
    bool IsRegularized,
    bool HasAnomaly,
    string? AnomalyNote);

/// <summary>Totals over every row of the filters, not just the page.</summary>
public sealed record DailyRegisterTotalsDto(
    int Days, int Present, int Absent, int HalfDay, int OnLeave, int WeeklyOff, int Holiday, int Pending,
    int LateDays, int Anomalies, int WorkedMinutes, int OtMinutes);

/// <param name="Department">The department filtered on; null for every department in scope.</param>
public sealed record DailyRegisterReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    string? Department,
    ReportPageInfo Paging,
    IReadOnlyList<DailyRegisterRowDto> Rows,
    DailyRegisterTotalsDto Totals);

// FR-9.2 Monthly Muster Roll

/// <param name="Paid">Paid days (<see cref="Domain.Reporting.PaidDays"/>): present, paid leave, weekly offs and holidays count 1, half days ½; with half-day leave the leave half counts only if the leave is paid (BR-11).</param>
/// <param name="NotProcessed">Days of employment with no processed attendance yet.</param>
public sealed record MusterRollTotalsDto(
    int Present, int Late, int HalfDay, int Absent, int Leave, int WeeklyOff, int Holiday, int Pending, int NotProcessed,
    decimal Paid, int WorkedMinutes, int OtMinutes);

/// <param name="Days">
/// One letter code per day of the month (spec §4.2): P present, L present but late, HD half day, A absent, LV leave,
/// WO weekly off, H holiday, PN pending; null where nothing is processed or the person wasn't employed.
/// </param>
public sealed record MusterRollRowDto(ReportEmployeeDto Employee, IReadOnlyList<string?> Days, MusterRollTotalsDto Totals);

/// <param name="Dates">The month's dates, matching each row's <see cref="MusterRollRowDto.Days"/>.</param>
public sealed record MusterRollReportDto(
    int Year,
    int Month,
    string? Department,
    IReadOnlyList<DateOnly> Dates,
    ReportPageInfo Paging,
    IReadOnlyList<MusterRollRowDto> Rows);

// FR-9.3 OT Summary

/// <summary>The OT of one day type at one multiplier: two lines for a day type whose rate changed mid-month.</summary>
public sealed record OvertimeSummaryLineDto(DayType DayType, decimal Multiplier, int Days, int RawMinutes, int EquivalentMinutes);

/// <param name="Lines">By day type, then multiplier. Rejected OT is left out of every figure.</param>
/// <param name="ApprovedEquivalentMinutes">Approved by the manager, whatever the caps say.</param>
/// <param name="PayrollReadyEquivalentMinutes">Approved and not held by a cap (or released by HR): what payroll gets.</param>
/// <param name="CapHeldDays">Days above a cap that HR hasn't released (BR-07).</param>
public sealed record OvertimeSummaryRowDto(
    ReportEmployeeDto Employee,
    IReadOnlyList<OvertimeSummaryLineDto> Lines,
    int Days,
    int RawMinutes,
    int EquivalentMinutes,
    int ApprovedEquivalentMinutes,
    int PayrollReadyEquivalentMinutes,
    int PendingDays,
    int CapHeldDays);

/// <param name="Totals">Every employee of the filters together, by day type and multiplier.</param>
public sealed record OvertimeSummaryReportDto(
    int Year,
    int Month,
    string? Department,
    ReportPageInfo Paging,
    IReadOnlyList<OvertimeSummaryRowDto> Rows,
    IReadOnlyList<OvertimeSummaryLineDto> Totals);

// FR-9.4 Late Arrival / Early Departure

public enum LateEarlyKind
{
    /// <summary>Days with a late arrival, an early departure or both.</summary>
    Both = 1,
    Late = 2,
    Early = 3,
}

public sealed record LateEarlyRowDto(
    DateOnly Date,
    ReportEmployeeDto Employee,
    string? ShiftCode,
    TimeOnly? ShiftStart,
    TimeOnly? ShiftEnd,
    DateTime? FirstInLocal,
    DateTime? LastOutLocal,
    int LateInMinutes,
    int EarlyOutMinutes);

public sealed record LateEarlyTotalsDto(int Employees, int LateDays, int LateMinutes, int EarlyDays, int EarlyMinutes);

public sealed record LateEarlyReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    LateEarlyKind Kind,
    string? Department,
    ReportPageInfo Paging,
    IReadOnlyList<LateEarlyRowDto> Rows,
    LateEarlyTotalsDto Totals);

// FR-9.5 Leave Ledger

public enum LeaveLedgerEffect
{
    /// <summary>Approved: the days are taken.</summary>
    Taken = 1,

    /// <summary>Pending or approved by the manager only: the days are reserved (BR-13).</summary>
    Reserved = 2,

    /// <summary>Rejected or cancelled: nothing held.</summary>
    None = 3,
}

/// <param name="DaysInYear">The application's days that fall in the ledger's year.</param>
/// <param name="Change">What it does to the balance: minus the days while taken or reserved, 0 otherwise.</param>
/// <param name="Running">The available balance after this line.</param>
public sealed record LeaveLedgerEntryDto(
    Guid ApplicationId,
    DateTime AppliedAtUtc,
    DateOnly FromDate,
    DateOnly ToDate,
    decimal DaysInYear,
    LeaveApplicationStatus Status,
    LeaveLedgerEffect Effect,
    decimal Change,
    decimal Running);

/// <param name="Granted">Opening + carried forward + accrued + adjustment: where the running balance starts.</param>
public sealed record LeaveLedgerTypeDto(
    Guid LeaveTypeId,
    string Code,
    string Name,
    bool IsPaid,
    decimal Opening,
    decimal CarriedForward,
    decimal Accrued,
    decimal Adjustment,
    decimal Granted,
    decimal Taken,
    decimal Pending,
    decimal Available,
    IReadOnlyList<LeaveLedgerEntryDto> Entries);

public sealed record LeaveLedgerEmployeeDto(ReportEmployeeDto Employee, IReadOnlyList<LeaveLedgerTypeDto> Types);

/// <param name="Paging">Counts employees, not ledger lines.</param>
public sealed record LeaveLedgerReportDto(
    int Year,
    string? Department,
    ReportPageInfo Paging,
    IReadOnlyList<LeaveLedgerEmployeeDto> Employees);

// FR-9.6 Absenteeism trend

/// <param name="ScheduledDays">Processed working days: present, half day, absent or on leave.</param>
/// <param name="Rate">(Absent + ½ half days) ÷ scheduled days, 0 to 1; planned leave isn't absenteeism.</param>
public sealed record AbsenteeismPointDto(int Year, int Month, int ScheduledDays, int AbsentDays, int HalfDays, int LeaveDays, decimal Rate);

/// <param name="Months">One point per month of the range, empty months included.</param>
public sealed record AbsenteeismDepartmentDto(
    Guid DepartmentId, string Code, string Name, IReadOnlyList<AbsenteeismPointDto> Months, AbsenteeismPointDto Total);

/// <param name="Departments">By the employees' current department.</param>
/// <param name="Company">Every department together, per month.</param>
public sealed record AbsenteeismReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    string? Department,
    IReadOnlyList<AbsenteeismDepartmentDto> Departments,
    IReadOnlyList<AbsenteeismPointDto> Company);
