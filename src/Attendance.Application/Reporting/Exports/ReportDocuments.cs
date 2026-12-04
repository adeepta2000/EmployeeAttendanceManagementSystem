using System.Globalization;
using Attendance.Domain.Leave;
using Attendance.Domain.Reporting;
using Attendance.Domain.Scheduling;

namespace Attendance.Application.Reporting.Exports;

/// <summary>Lays each report out as a <see cref="ReportDocument"/>: its columns, rows and totals.</summary>
internal static class ReportDocuments
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static ReportDocument From(DailyRegisterReportDto report, DateTime nowUtc) => new(
        ReportKind.DailyRegister,
        "Daily Attendance Register",
        $"attendance-register-{report.FromDate:yyyy-MM-dd}-{report.ToDate:yyyy-MM-dd}",
        Criteria(Range(report.FromDate, report.ToDate), report.Department),
        Landscape: true,
        FrozenColumns: 3,
        [
            new("Date", ReportValueKind.Date, 11),
            new("Code", ReportValueKind.Text, 11),
            new("Employee", ReportValueKind.Text, 24),
            new("Department", ReportValueKind.Text, 18),
            new("Shift", ReportValueKind.Text, 9),
            new("Day", ReportValueKind.Text, 10),
            new("Status", ReportValueKind.Text, 10),
            new("In", ReportValueKind.Time, 7),
            new("Out", ReportValueKind.Time, 7),
            new("Worked", ReportValueKind.Minutes, 8),
            new("Late", ReportValueKind.Minutes, 7),
            new("Early out", ReportValueKind.Minutes, 9),
            new("OT", ReportValueKind.Minutes, 7),
            new("Note", ReportValueKind.Text, 28),
        ],
        [.. report.Rows.Select(r => Row(
            r.Date, r.Employee.EmployeeCode, r.Employee.Name, r.Employee.Department, r.ShiftCode, DayTypeName(r.DayType),
            StatusName(r.Status), r.FirstInLocal, r.LastOutLocal, r.WorkedMinutes, r.LateInMinutes, r.EarlyOutMinutes, r.OtMinutes,
            Note(r)))],
        Row("Total", $"{report.Totals.Days} days", $"P {report.Totals.Present} · A {report.Totals.Absent} · HD {report.Totals.HalfDay} · LV {report.Totals.OnLeave}",
            null, null, null, null, null, null, report.Totals.WorkedMinutes, null, null, report.Totals.OtMinutes, $"{report.Totals.LateDays} late, {report.Totals.Anomalies} anomalies"),
        [],
        nowUtc);

    public static ReportDocument From(MusterRollReportDto report, DateTime nowUtc)
    {
        var month = new DateOnly(report.Year, report.Month, 1);
        var columns = new List<ReportColumn>
        {
            new("Code", ReportValueKind.Text, 11),
            new("Employee", ReportValueKind.Text, 22),
        };
        columns.AddRange(report.Dates.Select(d => new ReportColumn(
            string.Create(Invariant, $"{d.Day}\n{d.DayOfWeek.ToString()[..2]}"), ReportValueKind.Code, 4)));
        columns.AddRange(
        [
            new("P", ReportValueKind.Integer, 4.5),
            new("L", ReportValueKind.Integer, 4.5),
            new("HD", ReportValueKind.Integer, 4.5),
            new("A", ReportValueKind.Integer, 4.5),
            new("LV", ReportValueKind.Integer, 4.5),
            new("WO", ReportValueKind.Integer, 4.5),
            new("H", ReportValueKind.Integer, 4.5),
            new("Paid", ReportValueKind.Decimal, 6),
            new("Worked", ReportValueKind.Minutes, 8),
            new("OT", ReportValueKind.Minutes, 7),
        ]);

        var rows = report.Rows.Select(r =>
        {
            var t = r.Totals;
            var cells = new List<object?> { r.Employee.EmployeeCode, r.Employee.Name };
            cells.AddRange(r.Days);
            // P counts every present day; L those of them that were late, as the letters in the grid show.
            cells.AddRange([t.Present - t.Late, t.Late, t.HalfDay, t.Absent, t.Leave, t.WeeklyOff, t.Holiday, t.Paid, t.WorkedMinutes, t.OtMinutes]);
            return (IReadOnlyList<object?>)cells;
        }).ToList();

        return new ReportDocument(
            ReportKind.MusterRoll,
            "Monthly Muster Roll",
            $"muster-roll-{month:yyyy-MM}",
            Criteria(month.ToString("MMMM yyyy", Invariant), report.Department),
            Landscape: true,
            FrozenColumns: 2,
            columns,
            rows,
            Totals: null,
            ["P present · L present, late · HD half day · A absent · LV leave · WO weekly off · H holiday · PN pending · blank: not processed",
             "Paid: present, paid leave, weekly offs and holidays count 1, half days ½; with half-day leave, the leave half counts only if the leave is paid."],
            nowUtc);
    }

    public static ReportDocument From(OvertimeSummaryReportDto report, DateTime nowUtc)
    {
        var month = new DateOnly(report.Year, report.Month, 1);

        object?[] ByDayType(IReadOnlyList<OvertimeSummaryLineDto> lines) =>
        [
            .. new[] { DayType.Working, DayType.WeeklyOff, DayType.Holiday }.SelectMany(type =>
            {
                var mine = lines.Where(l => l.DayType == type).ToList();
                return new object?[] { mine.Sum(l => l.RawMinutes), mine.Sum(l => l.EquivalentMinutes) };
            }),
        ];

        static string Rates(IEnumerable<OvertimeSummaryLineDto> lines) => string.Join(", ", lines.Select(l =>
            string.Create(Invariant, $"{DayTypeShort(l.DayType)} {l.Multiplier:0.0#}×")));

        var rows = report.Rows.Select(r => (IReadOnlyList<object?>)
        [
            r.Employee.EmployeeCode, r.Employee.Name, r.Employee.Department, r.Days,
            .. ByDayType(r.Lines),
            r.RawMinutes, r.EquivalentMinutes, r.ApprovedEquivalentMinutes, r.PayrollReadyEquivalentMinutes,
            r.PendingDays, r.CapHeldDays, Rates(r.Lines),
        ]).ToList();

        IReadOnlyList<object?> totals =
        [
            "Total", null, null, report.Totals.Sum(l => l.Days),
            .. ByDayType(report.Totals),
            report.Totals.Sum(l => l.RawMinutes), report.Totals.Sum(l => l.EquivalentMinutes),
            report.Rows.Sum(r => r.ApprovedEquivalentMinutes), report.Rows.Sum(r => r.PayrollReadyEquivalentMinutes),
            report.Rows.Sum(r => r.PendingDays), report.Rows.Sum(r => r.CapHeldDays), Rates(report.Totals),
        ];

        return new ReportDocument(
            ReportKind.OvertimeSummary,
            "Overtime Summary",
            $"overtime-summary-{month:yyyy-MM}",
            Criteria(month.ToString("MMMM yyyy", Invariant), report.Department),
            Landscape: true,
            FrozenColumns: 2,
            [
                new("Code", ReportValueKind.Text, 11),
                new("Employee", ReportValueKind.Text, 22),
                new("Department", ReportValueKind.Text, 16),
                new("Days", ReportValueKind.Integer, 6),
                new("Working OT", ReportValueKind.Minutes, 9),
                new("Working ×", ReportValueKind.Minutes, 9),
                new("Weekly off OT", ReportValueKind.Minutes, 9),
                new("Weekly off ×", ReportValueKind.Minutes, 9),
                new("Holiday OT", ReportValueKind.Minutes, 9),
                new("Holiday ×", ReportValueKind.Minutes, 9),
                new("Total OT", ReportValueKind.Minutes, 9),
                new("Total ×", ReportValueKind.Minutes, 9),
                new("Approved ×", ReportValueKind.Minutes, 9),
                new("Payroll ×", ReportValueKind.Minutes, 9),
                new("Pending", ReportValueKind.Integer, 8),
                new("Cap held", ReportValueKind.Integer, 8),
                new("Rates", ReportValueKind.Text, 20),
            ],
            rows,
            totals,
            ["OT: minutes worked as overtime. ×: equivalent minutes, OT × the day's multiplier. Rejected OT is left out.",
             "Payroll: approved and not held by a cap (BR-07). Cap held: days above a cap that HR hasn't released."],
            nowUtc);
    }

    public static ReportDocument From(LateEarlyReportDto report, DateTime nowUtc) => new(
        ReportKind.LateEarly,
        report.Kind switch
        {
            LateEarlyKind.Late => "Late Arrivals",
            LateEarlyKind.Early => "Early Departures",
            _ => "Late Arrivals and Early Departures",
        },
        $"late-early-{report.FromDate:yyyy-MM-dd}-{report.ToDate:yyyy-MM-dd}",
        Criteria(Range(report.FromDate, report.ToDate), report.Department),
        Landscape: false,
        FrozenColumns: 3,
        [
            new("Date", ReportValueKind.Date, 11),
            new("Code", ReportValueKind.Text, 11),
            new("Employee", ReportValueKind.Text, 22),
            new("Department", ReportValueKind.Text, 16),
            new("Shift", ReportValueKind.Text, 13),
            new("In", ReportValueKind.Time, 7),
            new("Out", ReportValueKind.Time, 7),
            new("Late", ReportValueKind.Minutes, 7),
            new("Early out", ReportValueKind.Minutes, 9),
        ],
        [.. report.Rows.Select(r => Row(
            r.Date, r.Employee.EmployeeCode, r.Employee.Name, r.Employee.Department,
            r.ShiftStart is { } start && r.ShiftEnd is { } end ? string.Create(Invariant, $"{start:HH\\:mm}–{end:HH\\:mm}") : r.ShiftCode,
            r.FirstInLocal, r.LastOutLocal, r.LateInMinutes, r.EarlyOutMinutes))],
        Row("Total", $"{report.Totals.Employees} people", $"{report.Totals.LateDays} late, {report.Totals.EarlyDays} early",
            null, null, null, null, report.Totals.LateMinutes, report.Totals.EarlyMinutes),
        [],
        nowUtc);

    public static ReportDocument From(LeaveLedgerReportDto report, DateTime nowUtc)
    {
        var rows = new List<IReadOnlyList<object?>>();
        foreach (var employee in report.Employees)
        {
            foreach (var type in employee.Types)
            {
                void Line(string entry, DateOnly? from, DateOnly? to, string? status, decimal? change, decimal running) =>
                    rows.Add(Row(employee.Employee.EmployeeCode, employee.Employee.Name, type.Code, entry, from, to, status, change, running));

                Line("Opening", null, null, null, type.Opening, type.Opening);
                var running = type.Opening;
                foreach (var (label, value) in new[] { ("Carried forward", type.CarriedForward), ("Accrued", type.Accrued), ("Adjustment", type.Adjustment) })
                {
                    if (value != 0)
                    {
                        running += value;
                        Line(label, null, null, null, value, running);
                    }
                }

                foreach (var entry in type.Entries)
                {
                    Line(
                        string.Create(Invariant, $"Applied {Dhaka(entry.AppliedAtUtc):yyyy-MM-dd}, {entry.DaysInYear:0.##} days"),
                        entry.FromDate, entry.ToDate, LeaveStatusName(entry.Status), entry.Change, entry.Running);
                }

                Line("Available", null, null, null, null, type.Available);
            }
        }

        return new ReportDocument(
            ReportKind.LeaveLedger,
            "Leave Ledger",
            string.Create(Invariant, $"leave-ledger-{report.Year}"),
            Criteria(report.Year.ToString(Invariant), report.Department),
            Landscape: false,
            FrozenColumns: 2,
            [
                new("Code", ReportValueKind.Text, 11),
                new("Employee", ReportValueKind.Text, 22),
                new("Leave", ReportValueKind.Text, 8),
                new("Entry", ReportValueKind.Text, 28),
                new("From", ReportValueKind.Date, 11),
                new("To", ReportValueKind.Date, 11),
                new("Status", ReportValueKind.Text, 16),
                new("Change", ReportValueKind.Decimal, 8),
                new("Balance", ReportValueKind.Decimal, 8),
            ],
            rows,
            Totals: null,
            ["Pending applications hold their days until decided (BR-13); rejected and cancelled ones hold nothing."],
            nowUtc);
    }

    public static ReportDocument From(AbsenteeismReportDto report, DateTime nowUtc)
    {
        IReadOnlyList<object?> Line(string code, string name, AbsenteeismPointDto p, string month) =>
            Row(code, name, month, p.ScheduledDays, p.AbsentDays, p.HalfDays, p.LeaveDays, p.Rate);

        static string MonthName(AbsenteeismPointDto p) => new DateOnly(p.Year, p.Month, 1).ToString("MMM yyyy", Invariant);

        var rows = new List<IReadOnlyList<object?>>();
        foreach (var department in report.Departments)
        {
            rows.AddRange(department.Months.Select(p => Line(department.Code, department.Name, p, MonthName(p))));
            rows.Add(Line(department.Code, department.Name, department.Total, "All months"));
        }

        rows.AddRange(report.Company.Select(p => Line("", "All departments", p, MonthName(p))));

        return new ReportDocument(
            ReportKind.Absenteeism,
            "Absenteeism by Department",
            $"absenteeism-{report.FromDate:yyyy-MM-dd}-{report.ToDate:yyyy-MM-dd}",
            Criteria(Range(report.FromDate, report.ToDate), report.Department),
            Landscape: false,
            FrozenColumns: 2,
            [
                new("Code", ReportValueKind.Text, 11),
                new("Department", ReportValueKind.Text, 22),
                new("Month", ReportValueKind.Text, 11),
                new("Scheduled", ReportValueKind.Integer, 10),
                new("Absent", ReportValueKind.Integer, 8),
                new("Half days", ReportValueKind.Integer, 9),
                new("Leave", ReportValueKind.Integer, 8),
                new("Rate", ReportValueKind.Percent, 8),
            ],
            rows,
            Totals: null,
            ["Scheduled: processed working days (present, half day, absent, leave). Rate: (absent + ½ half days) ÷ scheduled; leave isn't counted as absence.",
             "Employees are counted in their current department."],
            nowUtc);
    }

    private static IReadOnlyList<object?> Row(params object?[] cells) => cells;

    private static List<string> Criteria(string period, string? department) =>
        [period, $"Department: {department ?? "All departments in scope"}"];

    private static string Range(DateOnly from, DateOnly to) =>
        from == to ? from.ToString("d MMMM yyyy", Invariant) : $"{from.ToString("d MMM yyyy", Invariant)} to {to.ToString("d MMM yyyy", Invariant)}";

    private static string? Note(DailyRegisterRowDto row) =>
        string.Join("; ", new[] { row.IsRegularized ? "Regularized" : null, row.AnomalyNote }.Where(n => !string.IsNullOrEmpty(n))) is { Length: > 0 } note
            ? note
            : null;

    private static DateTime Dhaka(DateTime utc) => Domain.Common.BusinessTime.ToLocal(utc);

    private static string DayTypeName(DayType type) => type switch
    {
        DayType.WeeklyOff => "Weekly off",
        DayType.Holiday => "Holiday",
        _ => "Working",
    };

    private static string DayTypeShort(DayType type) => type switch
    {
        DayType.WeeklyOff => "WO",
        DayType.Holiday => "H",
        _ => "W",
    };

    private static string StatusName(Domain.Processing.AttendanceStatus status) => status switch
    {
        Domain.Processing.AttendanceStatus.HalfDay => "Half day",
        Domain.Processing.AttendanceStatus.OnLeave => "On leave",
        Domain.Processing.AttendanceStatus.WeeklyOff => "Weekly off",
        _ => status.ToString(),
    };

    private static string LeaveStatusName(LeaveApplicationStatus status) => status switch
    {
        LeaveApplicationStatus.ManagerApproved => "Manager approved",
        _ => status.ToString(),
    };
}
