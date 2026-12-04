using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Scheduling.Abstractions;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Leave;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Dashboards;

public enum DashboardKind
{
    /// <summary>The whole company (HR).</summary>
    Company = 1,

    /// <summary>The caller's reporting tree, without the caller (a manager).</summary>
    Team = 2,
}

/// <summary>
/// One dashboard (spec §4.4 "HR dashboard"): the four questions above the fold, for the company or a manager's team.
/// </summary>
/// <param name="Headcount">Active employees employed today.</param>
public sealed record DashboardDto(
    DashboardKind Kind,
    DateOnly Date,
    DateTime GeneratedAtUtc,
    int Headcount,
    DashboardTodayDto Today,
    IReadOnlyList<AttendanceTrendPointDto> Trend,
    IReadOnlyList<DepartmentAttendanceDto> Departments,
    DashboardAttentionDto Attention);

/// <summary>
/// Today, live from the punches so far (<see cref="LiveDayStatus"/>), since today isn't processed until tonight.
/// <see cref="Late"/> is part of <see cref="Present"/>.
/// </summary>
/// <param name="Expected">Working today and not on full-day leave.</param>
/// <param name="NotYetIn">Expected, no punch, and the shift's start plus grace hasn't passed (or there's no shift).</param>
/// <param name="Off">A weekly off or holiday, without a punch.</param>
public sealed record DashboardTodayDto(int Expected, int Present, int Late, int OnLeave, int Absent, int NotYetIn, int Off);

/// <summary>A processed day (30 days, ending yesterday).</summary>
/// <param name="Late">Present or half-day rows that came late.</param>
/// <param name="Off">Weekly offs and holidays.</param>
/// <param name="Pending">Rows whose window hadn't closed when processed.</param>
/// <param name="Employed">Employees in scope employed that day, processed or not.</param>
/// <param name="AttendanceRate">(Present + ½ HalfDay) ÷ (Present + HalfDay + Absent): of the people expected and not on
/// leave, the share who came; null without any.</param>
public sealed record AttendanceTrendPointDto(
    DateOnly Date, int Present, int Late, int HalfDay, int Absent, int OnLeave, int Off, int Pending, int Employed, decimal? AttendanceRate);

/// <summary>A department over the trend's 30 days, by employees' current department. Sorted worst attendance first.</summary>
public sealed record DepartmentAttendanceDto(
    Guid DepartmentId, string Code, string Name, int Present, int HalfDay, int Absent, int OnLeave, decimal? AttendanceRate);

/// <summary>"Needs your attention" (spec §4.4).</summary>
/// <param name="PendingLeave">Leave waiting for a manager or HR.</param>
/// <param name="PendingOvertime">OT records waiting for a manager, dated from <see cref="OvertimeFrom"/>.</param>
/// <param name="OvertimeCapBreaches">OT above a cap that HR hasn't released (not rejected), dated from <see cref="OvertimeFrom"/>.</param>
/// <param name="Anomalies">Processed days still flagged with an anomaly in the trend window, outside locked months.</param>
/// <param name="UnprocessedEmployeeDays">Employee-days of the trend window, outside locked months, with no closed row.</param>
/// <param name="UnprocessedDates">The dates behind that count, with how many employees each is missing.</param>
public sealed record DashboardAttentionDto(
    int PendingLeave,
    int PendingRegularizations,
    int PendingOvertime,
    int OvertimeCapBreaches,
    int Anomalies,
    int UnprocessedEmployeeDays,
    IReadOnlyList<UnprocessedDateDto> UnprocessedDates,
    DateOnly OvertimeFrom);

public sealed record UnprocessedDateDto(DateOnly Date, int Missing);

/// <summary>The company dashboard. Needs <c>report.view</c> and <c>scope.company</c> (the controller's policies).</summary>
public sealed record GetCompanyDashboardQuery : IQuery<DashboardDto>;

/// <summary>A manager's dashboard over their reporting tree (FR-8.3). Needs <c>report.view</c>.</summary>
/// <param name="DirectOnly">Only the people who report to the caller directly (screen 12), not their reports' reports.</param>
public sealed record GetTeamDashboardQuery(bool DirectOnly = false) : IQuery<DashboardDto>;

/// <summary>Which of today's live figures to list (the dashboards' click-through).</summary>
public enum LiveTodayFilter
{
    Present = 1,

    /// <summary>Present, and came late.</summary>
    Late = 2,

    Absent = 3,
    OnLeave = 4,
    NotYetIn = 5,
}

/// <summary>One person behind a figure of <see cref="DashboardTodayDto"/>.</summary>
/// <param name="FirstPunchLocal">The first punch in today's window, Asia/Dhaka time; null without one.</param>
/// <param name="ShiftStart">Today's shift start; null without a shift.</param>
public sealed record LiveTodayEmployeeDto(
    Guid EmployeeId,
    string EmployeeCode,
    string FullName,
    string? DepartmentName,
    LiveDayState State,
    bool IsLate,
    DateTime? FirstPunchLocal,
    TimeOnly? ShiftStart);

/// <summary>
/// The people behind one of today's figures, live from the punches (the dashboards' click-through: today is not in the
/// register until tonight's processing). <see cref="DashboardKind.Company"/> needs <c>scope.company</c>.
/// </summary>
/// <param name="DirectOnly">Team only: the caller's direct reports.</param>
public sealed record ListLiveTodayQuery(DashboardKind Kind, LiveTodayFilter Filter, bool DirectOnly = false) : IQuery<Result<IReadOnlyList<LiveTodayEmployeeDto>>>;

public static class DashboardErrors
{
    public static readonly Error CompanyScopeRequired = new(
        "dashboard.company_scope_required", "Only HR can see the whole company's day.", ErrorType.Forbidden);
}

internal sealed class ListLiveTodayQueryValidator : AbstractValidator<ListLiveTodayQuery>
{
    public ListLiveTodayQueryValidator()
    {
        RuleFor(q => q.Kind).IsInEnum();
        RuleFor(q => q.Filter).IsInEnum();
    }
}

internal sealed class GetCompanyDashboardQueryValidator : AbstractValidator<GetCompanyDashboardQuery>;

internal sealed class GetTeamDashboardQueryValidator : AbstractValidator<GetTeamDashboardQuery>;

public sealed record DashboardEmployee(long Id, long DepartmentId, DateOnly JoiningDate, DateOnly? SeparationDate, bool IsActive)
{
    public bool IsEmployedOn(DateOnly date) => JoiningDate <= date && (SeparationDate is null || SeparationDate >= date);
}

/// <summary>Processed rows of one date, department and status.</summary>
public sealed record DailyStatusCount(DateOnly Date, long DepartmentId, AttendanceStatus Status, int Rows, int Late, int Anomalies);

public sealed record DashboardPunch(long EmployeeId, DateTime TimeLocal, PunchType Type);

public sealed record DashboardLeaveDay(long EmployeeId, LeaveDayPortion Portion);

public sealed record DashboardPendingCounts(int Leave, int Regularizations, int Overtime, int OvertimeCapBreaches);

public sealed record DashboardDepartment(long Id, Guid PublicId, string Code, string Name);

public sealed record DashboardEmployeeName(long Id, Guid PublicId, string EmployeeCode, string FullName, string? DepartmentName);

/// <summary>The dashboards' reads: a fixed number of grouped, index-backed queries whatever the headcount.</summary>
public interface IDashboardRepository
{
    /// <summary>Employees in scope employed at any time from <paramref name="from"/> to <paramref name="to"/>, active or not.</summary>
    Task<IReadOnlyList<DashboardEmployee>> ListEmployeesAsync(EmployeeScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Live processed rows counted per date, current department and status.</summary>
    Task<IReadOnlyList<DailyStatusCount>> CountDailyAsync(EmployeeScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Punches in scope from <paramref name="fromLocal"/> up to <paramref name="toLocal"/>, Asia/Dhaka time.</summary>
    Task<IReadOnlyList<DashboardPunch>> ListPunchesAsync(EmployeeScope scope, DateTime fromLocal, DateTime toLocal, CancellationToken cancellationToken);

    /// <summary>Approved leave days on the date.</summary>
    Task<IReadOnlyList<DashboardLeaveDay>> ListApprovedLeaveAsync(EmployeeScope scope, DateOnly date, CancellationToken cancellationToken);

    Task<DashboardPendingCounts> CountPendingAsync(EmployeeScope scope, DateOnly overtimeFrom, CancellationToken cancellationToken);

    Task<IReadOnlyList<DashboardDepartment>> FindDepartmentsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);

    /// <summary>Code, name and current department of each employee, for listing them.</summary>
    Task<IReadOnlyList<DashboardEmployeeName>> FindEmployeeNamesAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);

    /// <summary>Employees whose reporting manager is <paramref name="managerEmployeeId"/>, active or not.</summary>
    Task<IReadOnlyList<long>> FindDirectReportIdsAsync(long managerEmployeeId, CancellationToken cancellationToken);
}

internal sealed class GetCompanyDashboardQueryHandler(EmployeeScopeResolver scopes, DashboardBuilder builder)
    : IQueryHandler<GetCompanyDashboardQuery, DashboardDto>
{
    // The policy already requires scope.company, so this is the whole company; the resolver keeps the rule in one place.
    public async Task<DashboardDto> HandleAsync(GetCompanyDashboardQuery query, CancellationToken cancellationToken) =>
        await builder.BuildAsync(DashboardKind.Company, await scopes.GetEmployeeScopeAsync(cancellationToken), cancellationToken);
}

internal sealed class GetTeamDashboardQueryHandler(DashboardScopes scopes, DashboardBuilder builder)
    : IQueryHandler<GetTeamDashboardQuery, DashboardDto>
{
    public async Task<DashboardDto> HandleAsync(GetTeamDashboardQuery query, CancellationToken cancellationToken) =>
        await builder.BuildAsync(DashboardKind.Team, await scopes.TeamAsync(query.DirectOnly, cancellationToken), cancellationToken);
}

internal sealed class ListLiveTodayQueryHandler(DashboardScopes scopes, EmployeeScopeResolver resolver, IUserContextService userContext, DashboardBuilder builder)
    : IQueryHandler<ListLiveTodayQuery, Result<IReadOnlyList<LiveTodayEmployeeDto>>>
{
    public async Task<Result<IReadOnlyList<LiveTodayEmployeeDto>>> HandleAsync(ListLiveTodayQuery query, CancellationToken cancellationToken)
    {
        EmployeeScope scope;
        if (query.Kind == DashboardKind.Company)
        {
            // The controller lets report.view through; the company list also needs company scope, like its dashboard.
            var current = await userContext.GetCurrentAsync(cancellationToken);
            if (!current.HasPermission(Domain.Identity.Permissions.Scope.Company))
            {
                return DashboardErrors.CompanyScopeRequired;
            }

            scope = await resolver.GetEmployeeScopeAsync(cancellationToken);
        }
        else
        {
            scope = await scopes.TeamAsync(query.DirectOnly, cancellationToken);
        }

        return Result<IReadOnlyList<LiveTodayEmployeeDto>>.Success(await builder.ListTodayAsync(scope, query.Filter, cancellationToken));
    }
}

/// <summary>The team a manager's dashboard covers: the whole reporting tree, or the direct reports only (screen 12).</summary>
internal sealed class DashboardScopes(IUserContextService userContext, IDashboardRepository dashboards)
{
    public async Task<EmployeeScope> TeamAsync(bool directOnly, CancellationToken cancellationToken)
    {
        if (!directOnly)
        {
            return EmployeeScope.Restricted(await userContext.GetReportingTreeAsync(cancellationToken));
        }

        var current = await userContext.GetCurrentAsync(cancellationToken);
        return EmployeeScope.Restricted(current.EmployeeId is { } me ? await dashboards.FindDirectReportIdsAsync(me, cancellationToken) : []);
    }
}

/// <summary>Builds either dashboard for a scope.</summary>
internal sealed class DashboardBuilder(
    IDashboardRepository dashboards,
    ICalendarRepository calendars,
    IAttendancePeriodLocks periodLocks,
    TimeProvider timeProvider)
{
    /// <summary>Days in the trend, ending yesterday (today is live).</summary>
    public const int TrendDays = 30;

    /// <summary>OT counts reach back to the first of the month this many months ago: older OT sits in closed payroll months.</summary>
    public const int OvertimeMonthsBack = 2;

    public async Task<DashboardDto> BuildAsync(DashboardKind kind, EmployeeScope scope, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var nowLocal = BusinessTime.ToLocal(nowUtc);
        var today = DateOnly.FromDateTime(nowLocal);
        var trendTo = today.AddDays(-1);
        var trendFrom = today.AddDays(-TrendDays);
        var overtimeFrom = new DateOnly(today.Year, today.Month, 1).AddMonths(-OvertimeMonthsBack);

        // A manager without reports: nothing to show, and nothing to ask the database.
        if (!scope.IsCompanyWide && scope.EmployeeIds.Count == 0)
        {
            return Empty(kind, today, nowUtc, trendFrom, overtimeFrom);
        }

        var employees = await dashboards.ListEmployeesAsync(scope, trendFrom, today, cancellationToken);
        var todays = employees.Where(e => e.IsActive && e.IsEmployedOn(today)).ToList();

        var live = await BuildTodayAsync(scope, todays, today, nowLocal, cancellationToken);
        var counts = await dashboards.CountDailyAsync(scope, trendFrom, trendTo, cancellationToken);
        var locked = (await periodLocks.FindLockedDatesAsync(trendFrom, trendTo, cancellationToken)).ToHashSet();
        var pending = await dashboards.CountPendingAsync(scope, overtimeFrom, cancellationToken);
        var departments = await dashboards.FindDepartmentsAsync([.. counts.Select(c => c.DepartmentId).Distinct()], cancellationToken);

        var trend = new List<AttendanceTrendPointDto>(TrendDays);
        var unprocessed = new List<UnprocessedDateDto>();
        var byDate = counts.ToLookup(c => c.Date);
        for (var date = trendFrom; date <= trendTo; date = date.AddDays(1))
        {
            var day = byDate[date].ToList();
            var employed = employees.Count(e => e.IsEmployedOn(date));
            trend.Add(Point(date, day, employed));

            var closed = day.Where(c => c.Status != AttendanceStatus.Pending).Sum(c => c.Rows);
            if (!locked.Contains(date) && employed > closed)
            {
                unprocessed.Add(new UnprocessedDateDto(date, employed - closed));
            }
        }

        var attention = new DashboardAttentionDto(
            pending.Leave,
            pending.Regularizations,
            pending.Overtime,
            pending.OvertimeCapBreaches,
            counts.Where(c => !locked.Contains(c.Date)).Sum(c => c.Anomalies),
            unprocessed.Sum(u => u.Missing),
            unprocessed,
            overtimeFrom);

        return new DashboardDto(kind, today, nowUtc, todays.Count, live, trend, Departments(counts, departments), attention);
    }

    /// <summary>The people behind one of today's figures, by employee code.</summary>
    public async Task<IReadOnlyList<LiveTodayEmployeeDto>> ListTodayAsync(EmployeeScope scope, LiveTodayFilter filter, CancellationToken cancellationToken)
    {
        if (!scope.IsCompanyWide && scope.EmployeeIds.Count == 0)
        {
            return [];
        }

        var nowLocal = BusinessTime.ToLocal(timeProvider.GetUtcNow().UtcDateTime);
        var today = DateOnly.FromDateTime(nowLocal);
        var employees = (await dashboards.ListEmployeesAsync(scope, today, today, cancellationToken))
            .Where(e => e.IsActive && e.IsEmployedOn(today))
            .ToList();

        var matches = (await ClassifyTodayAsync(scope, employees, today, nowLocal, cancellationToken))
            .Where(c => filter switch
            {
                LiveTodayFilter.Present => c.Status.State == LiveDayState.Present,
                LiveTodayFilter.Late => c.Status is { State: LiveDayState.Present, IsLate: true },
                LiveTodayFilter.Absent => c.Status.State == LiveDayState.Absent,
                LiveTodayFilter.OnLeave => c.Status.State == LiveDayState.OnLeave,
                LiveTodayFilter.NotYetIn => c.Status.State == LiveDayState.NotYetIn,
                _ => false,
            })
            .ToList();

        var names = (await dashboards.FindEmployeeNamesAsync([.. matches.Select(m => m.EmployeeId)], cancellationToken)).ToDictionary(n => n.Id);
        return [.. matches
            .Where(m => names.ContainsKey(m.EmployeeId))
            .Select(m =>
            {
                var name = names[m.EmployeeId];
                return new LiveTodayEmployeeDto(
                    name.PublicId, name.EmployeeCode, name.FullName, name.DepartmentName, m.Status.State, m.Status.IsLate, m.FirstPunchLocal, m.ShiftStart);
            })
            .OrderBy(e => e.EmployeeCode, StringComparer.Ordinal)];
    }

    private async Task<DashboardTodayDto> BuildTodayAsync(
        EmployeeScope scope, IReadOnlyList<DashboardEmployee> employees, DateOnly today, DateTime nowLocal, CancellationToken cancellationToken)
    {
        if (employees.Count == 0)
        {
            return new DashboardTodayDto(0, 0, 0, 0, 0, 0, 0);
        }

        int expected = 0, present = 0, late = 0, onLeave = 0, absent = 0, notYetIn = 0, off = 0;
        foreach (var (_, dayType, status, _, _) in await ClassifyTodayAsync(scope, employees, today, nowLocal, cancellationToken))
        {
            if (dayType == DayType.Working && status.State != LiveDayState.OnLeave)
            {
                expected++;
            }

            switch (status.State)
            {
                case LiveDayState.Present:
                    present++;
                    late += status.IsLate ? 1 : 0;
                    break;
                case LiveDayState.OnLeave:
                    onLeave++;
                    break;
                case LiveDayState.Absent:
                    absent++;
                    break;
                case LiveDayState.NotYetIn:
                    notYetIn++;
                    break;
                default:
                    off++;
                    break;
            }
        }

        return new DashboardTodayDto(expected, present, late, onLeave, absent, notYetIn, off);
    }

    private async Task<List<LiveClassification>> ClassifyTodayAsync(
        EmployeeScope scope, IReadOnlyList<DashboardEmployee> employees, DateOnly today, DateTime nowLocal, CancellationToken cancellationToken)
    {
        if (employees.Count == 0)
        {
            return [];
        }

        // A day either side: the punch window of today is trimmed against yesterday's and tomorrow's shifts (BR-12).
        var calendar = new CalendarService(await calendars.LoadAsync([.. employees.Select(e => e.Id)], today.AddDays(-1), today.AddDays(1), cancellationToken));

        // No window starts earlier than the evening before (a punch window opens at most hours before its shift).
        var punches = (await dashboards.ListPunchesAsync(scope, today.AddDays(-1).ToDateTime(new TimeOnly(12, 0)), nowLocal, cancellationToken))
            .ToLookup(p => p.EmployeeId);
        var leave = (await dashboards.ListApprovedLeaveAsync(scope, today, cancellationToken))
            .GroupBy(l => l.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Any(l => l.Portion == LeaveDayPortion.Full) ? LeaveDayPortion.Full : g.First().Portion);

        var result = new List<LiveClassification>(employees.Count);
        foreach (var employee in employees)
        {
            var day = calendar.GetDay(employee.Id, today);
            var shift = Terms(day.Shift);
            var window = PunchWindow.For(
                today, shift, Terms(calendar.GetEffectiveShift(employee.Id, today.AddDays(-1))), Terms(calendar.GetEffectiveShift(employee.Id, today.AddDays(1))));
            var portion = leave.TryGetValue(employee.Id, out var p) ? p : (LeaveDayPortion?)null;
            var own = punches[employee.Id].Select(x => (x.TimeLocal, x.Type)).ToList();
            var status = LiveDayStatus.Classify(day.DayType, shift, window, own, portion, today, nowLocal);
            var first = own.Where(x => window.Contains(x.TimeLocal) && x.TimeLocal <= nowLocal).Select(x => (DateTime?)x.TimeLocal).Min();
            result.Add(new LiveClassification(employee.Id, day.DayType, status, first, day.Shift?.StartTime));
        }

        return result;
    }

    private sealed record LiveClassification(long EmployeeId, DayType DayType, LiveDay Status, DateTime? FirstPunchLocal, TimeOnly? ShiftStart);

    private static ShiftTerms? Terms(Shift? shift) => shift is null ? null : ShiftTerms.From(shift);

    private static AttendanceTrendPointDto Point(DateOnly date, List<DailyStatusCount> day, int employed)
    {
        int Count(params AttendanceStatus[] statuses) => day.Where(c => statuses.Contains(c.Status)).Sum(c => c.Rows);
        var present = Count(AttendanceStatus.Present);
        var halfDay = Count(AttendanceStatus.HalfDay);
        var absent = Count(AttendanceStatus.Absent);
        return new AttendanceTrendPointDto(
            date,
            present,
            day.Where(c => c.Status is AttendanceStatus.Present or AttendanceStatus.HalfDay).Sum(c => c.Late),
            halfDay,
            absent,
            Count(AttendanceStatus.OnLeave),
            Count(AttendanceStatus.WeeklyOff, AttendanceStatus.Holiday),
            Count(AttendanceStatus.Pending),
            employed,
            Rate(present, halfDay, absent));
    }

    private static List<DepartmentAttendanceDto> Departments(IReadOnlyList<DailyStatusCount> counts, IReadOnlyList<DashboardDepartment> departments)
    {
        var byId = departments.ToDictionary(d => d.Id);
        return [.. counts
            .GroupBy(c => c.DepartmentId)
            .Where(g => byId.ContainsKey(g.Key))
            .Select(g =>
            {
                int Count(AttendanceStatus status) => g.Where(c => c.Status == status).Sum(c => c.Rows);
                var department = byId[g.Key];
                var present = Count(AttendanceStatus.Present);
                var halfDay = Count(AttendanceStatus.HalfDay);
                var absent = Count(AttendanceStatus.Absent);
                return new DepartmentAttendanceDto(
                    department.PublicId, department.Code, department.Name, present, halfDay, absent, Count(AttendanceStatus.OnLeave), Rate(present, halfDay, absent));
            })
            // Worst first (spec §4.4): the interesting end is the top. Departments with nothing to rate go last.
            .OrderBy(d => d.AttendanceRate ?? decimal.MaxValue)
            .ThenBy(d => d.Code, StringComparer.Ordinal)];
    }

    private static decimal? Rate(int present, int halfDay, int absent)
    {
        var expected = present + halfDay + absent;
        return expected == 0 ? null : Math.Round((present + (halfDay / 2m)) / expected, 4, MidpointRounding.AwayFromZero);
    }

    private static DashboardDto Empty(DashboardKind kind, DateOnly today, DateTime nowUtc, DateOnly trendFrom, DateOnly overtimeFrom)
    {
        var trend = Enumerable.Range(0, TrendDays)
            .Select(i => new AttendanceTrendPointDto(trendFrom.AddDays(i), 0, 0, 0, 0, 0, 0, 0, 0, null))
            .ToList();
        return new DashboardDto(
            kind, today, nowUtc, 0, new DashboardTodayDto(0, 0, 0, 0, 0, 0, 0), trend, [], new DashboardAttentionDto(0, 0, 0, 0, 0, 0, [], overtimeFrom));
    }
}
