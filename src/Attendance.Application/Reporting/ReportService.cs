using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Reporting.Abstractions;
using Attendance.Domain.Leave;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Results;

namespace Attendance.Application.Reporting;

/// <summary>
/// Builds the six reports (FR-9.1 to FR-9.6) for a given employee scope. The query handlers pass the caller's scope;
/// a background export passes the scope captured when it was requested, since the job has no signed-in user.
/// </summary>
internal sealed class ReportService(IReportRepository reports)
{
    public async Task<Result<DailyRegisterReportDto>> DailyRegisterAsync(
        DailyRegisterReportQuery query, EmployeeScope scope, bool all, CancellationToken cancellationToken)
    {
        var department = await FindDepartmentAsync(query.DepartmentId, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        var filter = new DailyFilter(query.FromDate, query.ToDate, department.Value?.Id, query.Status, DailyRowKind.All);
        var page = ReportPage.Of(query, all);
        var rows = await reports.ListDailyAsync(filter, scope, page, cancellationToken);
        var totals = await reports.SummarizeDailyAsync(filter, scope, cancellationToken);

        return new DailyRegisterReportDto(query.FromDate, query.ToDate, department.Value?.Name, Paging(rows.Total, page), rows.Rows, totals);
    }

    public async Task<Result<MusterRollReportDto>> MusterRollAsync(
        MusterRollReportQuery query, EmployeeScope scope, bool all, CancellationToken cancellationToken)
    {
        var department = await FindDepartmentAsync(query.DepartmentId, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        var first = new DateOnly(query.Year, query.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var dates = Enumerable.Range(0, last.Day).Select(first.AddDays).ToList();
        var page = ReportPage.Of(query, all);

        var employees = await reports.ListEmployedAsync(first, last, department.Value?.Id, scope, page, cancellationToken);
        var days = (await reports.LoadMusterDaysAsync([.. employees.Rows.Select(e => e.Id)], first, last, cancellationToken))
            .ToDictionary(d => (d.EmployeeId, d.Date));

        var rows = employees.Rows.Select(employee =>
        {
            var codes = new string?[dates.Count];
            int present = 0, late = 0, halfDay = 0, absent = 0, leave = 0, weeklyOff = 0, holiday = 0, pending = 0, notProcessed = 0, worked = 0, ot = 0;
            var paid = 0m;
            for (var i = 0; i < dates.Count; i++)
            {
                var date = dates[i];
                var employed = date >= employee.JoiningDate && (employee.SeparationDate is not { } separation || date <= separation);
                if (!days.TryGetValue((employee.Id, date), out var day))
                {
                    notProcessed += employed ? 1 : 0;
                    continue;
                }

                codes[i] = MusterCode(day);
                worked += day.WorkedMinutes;
                ot += day.OtMinutes;
                switch (day.Status)
                {
                    case AttendanceStatus.Present:
                        present++;
                        late += day.LateInMinutes > 0 ? 1 : 0;
                        paid += 1;
                        break;
                    case AttendanceStatus.HalfDay:
                        halfDay++;
                        paid += 0.5m;
                        break;
                    case AttendanceStatus.Absent:
                        absent++;
                        break;
                    case AttendanceStatus.OnLeave:
                        leave++;
                        paid += day.LeaveIsPaid == false ? 0 : 1;
                        break;
                    case AttendanceStatus.WeeklyOff:
                        weeklyOff++;
                        paid += 1;
                        break;
                    case AttendanceStatus.Holiday:
                        holiday++;
                        paid += 1;
                        break;
                    case AttendanceStatus.Pending:
                        pending++;
                        break;
                }
            }

            return new MusterRollRowDto(
                employee.Dto,
                codes,
                new MusterRollTotalsDto(present, late, halfDay, absent, leave, weeklyOff, holiday, pending, notProcessed, paid, worked, ot));
        }).ToList();

        return new MusterRollReportDto(query.Year, query.Month, department.Value?.Name, dates, Paging(employees.Total, page), rows);
    }

    public async Task<Result<OvertimeSummaryReportDto>> OvertimeSummaryAsync(
        OvertimeSummaryReportQuery query, EmployeeScope scope, bool all, CancellationToken cancellationToken)
    {
        var department = await FindDepartmentAsync(query.DepartmentId, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        var first = new DateOnly(query.Year, query.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var page = ReportPage.Of(query, all);

        var employees = await reports.ListOvertimeEmployeesAsync(first, last, department.Value?.Id, scope, page, cancellationToken);
        var lines = (await reports.LoadOvertimeAsync([.. employees.Rows.Select(e => e.Id)], first, last, cancellationToken))
            .ToLookup(l => l.EmployeeId);

        var rows = employees.Rows.Select(employee =>
        {
            var mine = lines[employee.Id].ToList();
            return new OvertimeSummaryRowDto(
                employee.Dto,
                Group(mine),
                mine.Count,
                mine.Sum(l => l.RawMinutes),
                mine.Sum(l => l.EquivalentMinutes),
                mine.Where(l => l.Status == OvertimeRecordStatus.Approved).Sum(l => l.EquivalentMinutes),
                mine.Where(l => l.Status == OvertimeRecordStatus.Approved && (!l.ExceedsCap || l.CapOverridden)).Sum(l => l.EquivalentMinutes),
                mine.Count(l => l.Status == OvertimeRecordStatus.Pending),
                mine.Count(l => l.ExceedsCap && !l.CapOverridden));
        }).ToList();

        // The totals cover every employee of the filters, so on a later page they still describe the whole report.
        var totals = all
            ? Group([.. lines.SelectMany(l => l)])
            : await TotalOvertimeAsync(first, last, department.Value?.Id, scope, cancellationToken);

        return new OvertimeSummaryReportDto(query.Year, query.Month, department.Value?.Name, Paging(employees.Total, page), rows, totals);
    }

    public async Task<Result<LateEarlyReportDto>> LateEarlyAsync(
        LateEarlyReportQuery query, EmployeeScope scope, bool all, CancellationToken cancellationToken)
    {
        var department = await FindDepartmentAsync(query.DepartmentId, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        var kind = query.Kind switch
        {
            LateEarlyKind.Late => DailyRowKind.Late,
            LateEarlyKind.Early => DailyRowKind.Early,
            _ => DailyRowKind.LateOrEarly,
        };
        var filter = new DailyFilter(query.FromDate, query.ToDate, department.Value?.Id, null, kind);
        var page = ReportPage.Of(query, all);
        var rows = await reports.ListLateEarlyAsync(filter, scope, page, cancellationToken);
        var totals = await reports.SummarizeLateEarlyAsync(filter, scope, cancellationToken);

        return new LateEarlyReportDto(query.FromDate, query.ToDate, query.Kind, department.Value?.Name, Paging(rows.Total, page), rows.Rows, totals);
    }

    public async Task<Result<LeaveLedgerReportDto>> LeaveLedgerAsync(
        LeaveLedgerReportQuery query, EmployeeScope scope, bool all, CancellationToken cancellationToken)
    {
        var department = await FindDepartmentAsync(query.DepartmentId, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        long? employeeId = null;
        if (query.EmployeeId is { } publicId)
        {
            employeeId = await reports.FindEmployeeIdAsync(publicId, scope, cancellationToken);
            if (employeeId is null)
            {
                return ReportErrors.EmployeeNotFound;
            }
        }

        var page = ReportPage.Of(query, all);
        var employees = await reports.ListLeaveEmployeesAsync(query.Year, employeeId, department.Value?.Id, scope, page, cancellationToken);
        var ids = employees.Rows.Select(e => e.Id).ToList();
        var balances = (await reports.LoadLeaveBalancesAsync(ids, query.Year, cancellationToken)).ToLookup(b => b.EmployeeId);
        var applications = (await reports.LoadLeaveApplicationsAsync(ids, query.Year, cancellationToken)).ToLookup(a => a.EmployeeId);

        var rows = employees.Rows
            .Select(employee => new LeaveLedgerEmployeeDto(employee.Dto, LeaveLedger.Build(balances[employee.Id], applications[employee.Id])))
            .ToList();

        return new LeaveLedgerReportDto(query.Year, department.Value?.Name, Paging(employees.Total, page), rows);
    }

    public async Task<Result<AbsenteeismReportDto>> AbsenteeismAsync(
        AbsenteeismReportQuery query, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var department = await FindDepartmentAsync(query.DepartmentId, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        var departments = await reports.ListDepartmentsAsync(department.Value?.Id, scope, cancellationToken);
        var counts = await reports.CountByDepartmentAndMonthAsync(query.FromDate, query.ToDate, department.Value?.Id, scope, cancellationToken);
        var months = new List<(int Year, int Month)>();
        for (var month = new DateOnly(query.FromDate.Year, query.FromDate.Month, 1); month <= query.ToDate; month = month.AddMonths(1))
        {
            months.Add((month.Year, month.Month));
        }

        var byDepartment = counts.ToLookup(c => c.DepartmentId);
        var rows = departments
            .Where(d => department.Value is not null || byDepartment[d.Id].Any())
            .Select(d =>
            {
                var mine = byDepartment[d.Id].ToList();
                return new AbsenteeismDepartmentDto(
                    d.PublicId,
                    d.Code,
                    d.Name,
                    [.. months.Select(m => Absenteeism.Point(m.Year, m.Month, mine.Where(c => c.Year == m.Year && c.Month == m.Month)))],
                    Absenteeism.Point(0, 0, mine));
            })
            .ToList();

        var company = months
            .Select(m => Absenteeism.Point(m.Year, m.Month, counts.Where(c => c.Year == m.Year && c.Month == m.Month)))
            .ToList();

        return new AbsenteeismReportDto(query.FromDate, query.ToDate, department.Value?.Name, rows, company);
    }

    private async Task<IReadOnlyList<OvertimeSummaryLineDto>> TotalOvertimeAsync(
        DateOnly from, DateOnly to, long? departmentId, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var everyone = await reports.ListOvertimeEmployeesAsync(from, to, departmentId, scope, null, cancellationToken);
        return Group(await reports.LoadOvertimeAsync([.. everyone.Rows.Select(e => e.Id)], from, to, cancellationToken));
    }

    private static List<OvertimeSummaryLineDto> Group(IReadOnlyCollection<OvertimeLine> lines) =>
        [.. lines
            .GroupBy(l => (l.DayType, l.Multiplier))
            .OrderBy(g => g.Key.DayType)
            .ThenBy(g => g.Key.Multiplier)
            .Select(g => new OvertimeSummaryLineDto(g.Key.DayType, g.Key.Multiplier, g.Count(), g.Sum(l => l.RawMinutes), g.Sum(l => l.EquivalentMinutes)))];

    /// <summary>The muster roll's letter for a processed day (spec §4.2's codes; L is a late Present day, as on screen 7).</summary>
    internal static string MusterCode(MusterDay day) => day.Status switch
    {
        AttendanceStatus.Present => day.LateInMinutes > 0 ? "L" : "P",
        AttendanceStatus.Absent => "A",
        AttendanceStatus.HalfDay => "HD",
        AttendanceStatus.OnLeave => "LV",
        AttendanceStatus.WeeklyOff => "WO",
        AttendanceStatus.Holiday => "H",
        _ => "PN",
    };

    private static ReportPageInfo Paging(int total, ReportPage? page) =>
        page is null ? new ReportPageInfo(total, 1, total) : new ReportPageInfo(total, page.Number, page.Size);

    private async Task<Result<(long Id, string Name)?>> FindDepartmentAsync(Guid? publicId, CancellationToken cancellationToken)
    {
        if (publicId is not { } id)
        {
            return Result<(long Id, string Name)?>.Success(null);
        }

        var found = await reports.FindDepartmentAsync(id, cancellationToken);
        return found is null ? ReportErrors.DepartmentNotFound : Result<(long Id, string Name)?>.Success(found);
    }
}

/// <summary>The running ledger of one employee's year (FR-9.5), from their balances and applications.</summary>
internal static class LeaveLedger
{
    public static IReadOnlyList<LeaveLedgerTypeDto> Build(IEnumerable<LeaveBalanceLine> balances, IEnumerable<LeaveApplicationLine> applications)
    {
        var byType = applications.ToLookup(a => a.LeaveTypeId);
        var types = balances
            .Select(b => (b.LeaveTypeId, b.Code, b.Name, b.IsPaid, Balance: (LeaveBalanceLine?)b))
            .Concat(byType
                .Where(g => !balances.Any(b => b.LeaveTypeId == g.Key))
                .Select(g => g.First())
                .Select(a => (a.LeaveTypeId, Code: a.LeaveTypeCode, Name: a.LeaveTypeName, IsPaid: a.LeaveTypeIsPaid, Balance: (LeaveBalanceLine?)null)))
            .OrderBy(t => t.Code, StringComparer.Ordinal);

        return [.. types.Select(type =>
        {
            var balance = type.Balance;
            var granted = balance is null ? 0 : balance.Opening + balance.CarriedForward + balance.Accrued + balance.Adjustment;
            var running = granted;
            var entries = new List<LeaveLedgerEntryDto>();
            foreach (var application in byType[type.LeaveTypeId].OrderBy(a => a.AppliedAtUtc).ThenBy(a => a.FromDate))
            {
                var effect = application.Status switch
                {
                    LeaveApplicationStatus.Approved => LeaveLedgerEffect.Taken,
                    LeaveApplicationStatus.Pending or LeaveApplicationStatus.ManagerApproved => LeaveLedgerEffect.Reserved,
                    _ => LeaveLedgerEffect.None,
                };
                var change = effect == LeaveLedgerEffect.None ? 0 : -application.DaysInYear;
                running += change;
                entries.Add(new LeaveLedgerEntryDto(
                    application.ApplicationId, application.AppliedAtUtc, application.FromDate, application.ToDate,
                    application.DaysInYear, application.Status, effect, change, running));
            }

            return new LeaveLedgerTypeDto(
                type.LeaveTypeId,
                type.Code,
                type.Name,
                type.IsPaid,
                balance?.Opening ?? 0,
                balance?.CarriedForward ?? 0,
                balance?.Accrued ?? 0,
                balance?.Adjustment ?? 0,
                granted,
                balance?.Taken ?? 0,
                balance?.Pending ?? 0,
                balance?.Available ?? running,
                entries);
        })];
    }
}

internal static class Absenteeism
{
    public static AbsenteeismPointDto Point(int year, int month, IEnumerable<AbsenteeismCount> counts)
    {
        int Days(AttendanceStatus status) => counts.Where(c => c.Status == status).Sum(c => c.Days);

        var absent = Days(AttendanceStatus.Absent);
        var halfDays = Days(AttendanceStatus.HalfDay);
        var leave = Days(AttendanceStatus.OnLeave);
        var scheduled = Days(AttendanceStatus.Present) + absent + halfDays + leave;
        var rate = scheduled == 0 ? 0 : Math.Round((absent + (halfDays / 2m)) / scheduled, 4, MidpointRounding.AwayFromZero);
        return new AbsenteeismPointDto(year, month, scheduled, absent, halfDays, leave, rate);
    }
}

internal sealed class DailyRegisterReportQueryHandler(ReportService reports, EmployeeScopeResolver scopes)
    : IQueryHandler<DailyRegisterReportQuery, Result<DailyRegisterReportDto>>
{
    public async Task<Result<DailyRegisterReportDto>> HandleAsync(DailyRegisterReportQuery query, CancellationToken cancellationToken) =>
        await reports.DailyRegisterAsync(query, await scopes.GetEmployeeScopeAsync(cancellationToken), all: false, cancellationToken);
}

internal sealed class MusterRollReportQueryHandler(ReportService reports, EmployeeScopeResolver scopes)
    : IQueryHandler<MusterRollReportQuery, Result<MusterRollReportDto>>
{
    public async Task<Result<MusterRollReportDto>> HandleAsync(MusterRollReportQuery query, CancellationToken cancellationToken) =>
        await reports.MusterRollAsync(query, await scopes.GetEmployeeScopeAsync(cancellationToken), all: false, cancellationToken);
}

internal sealed class OvertimeSummaryReportQueryHandler(ReportService reports, EmployeeScopeResolver scopes)
    : IQueryHandler<OvertimeSummaryReportQuery, Result<OvertimeSummaryReportDto>>
{
    public async Task<Result<OvertimeSummaryReportDto>> HandleAsync(OvertimeSummaryReportQuery query, CancellationToken cancellationToken) =>
        await reports.OvertimeSummaryAsync(query, await scopes.GetEmployeeScopeAsync(cancellationToken), all: false, cancellationToken);
}

internal sealed class LateEarlyReportQueryHandler(ReportService reports, EmployeeScopeResolver scopes)
    : IQueryHandler<LateEarlyReportQuery, Result<LateEarlyReportDto>>
{
    public async Task<Result<LateEarlyReportDto>> HandleAsync(LateEarlyReportQuery query, CancellationToken cancellationToken) =>
        await reports.LateEarlyAsync(query, await scopes.GetEmployeeScopeAsync(cancellationToken), all: false, cancellationToken);
}

internal sealed class LeaveLedgerReportQueryHandler(ReportService reports, EmployeeScopeResolver scopes)
    : IQueryHandler<LeaveLedgerReportQuery, Result<LeaveLedgerReportDto>>
{
    public async Task<Result<LeaveLedgerReportDto>> HandleAsync(LeaveLedgerReportQuery query, CancellationToken cancellationToken) =>
        await reports.LeaveLedgerAsync(query, await scopes.GetEmployeeScopeAsync(cancellationToken), all: false, cancellationToken);
}

internal sealed class AbsenteeismReportQueryHandler(ReportService reports, EmployeeScopeResolver scopes)
    : IQueryHandler<AbsenteeismReportQuery, Result<AbsenteeismReportDto>>
{
    public async Task<Result<AbsenteeismReportDto>> HandleAsync(AbsenteeismReportQuery query, CancellationToken cancellationToken) =>
        await reports.AbsenteeismAsync(query, await scopes.GetEmployeeScopeAsync(cancellationToken), cancellationToken);
}
