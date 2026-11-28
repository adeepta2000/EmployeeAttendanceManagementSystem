using Attendance.Application.Capture;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Organization;
using Attendance.Application.Organization.Abstractions;
using Attendance.Application.Processing.Abstractions;
using Attendance.Application.Scheduling;
using Attendance.Application.Scheduling.Abstractions;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Processing.Daily;

/// <summary>
/// The filters of the daily register (screen 19), My Attendance (screen 7) and their summaries. Everything is
/// inside the caller's scope (FR-8.3): an employee sees their own days, a manager their reporting tree, HR
/// everyone.
/// </summary>
/// <param name="FromDate">First date, inclusive; at most <see cref="ScheduleLimits.MaxRangeDays"/> dates.</param>
/// <param name="EmployeeId">PublicId of one employee; one outside the caller's scope never matches.</param>
/// <param name="DepartmentId">PublicId of a department: its own employees, not sub-departments'.</param>
/// <param name="Search">Part of an employee code or name.</param>
public sealed record AttendanceDailyFilter(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? EmployeeId = null,
    Guid? DepartmentId = null,
    string? Search = null);

/// <summary>A page of processed days, newest date first and then by employee code.</summary>
/// <param name="Status">Only days with this status.</param>
/// <param name="Late">Only days with late-in minutes (the register's "Late" filter: L in the muster roll).</param>
/// <param name="Anomaly">Only days with an anomaly, such as a missing out punch.</param>
public sealed record ListAttendanceDailyQuery(
    AttendanceDailyFilter Filter,
    AttendanceStatus? Status = null,
    bool Late = false,
    bool Anomaly = false,
    int Page = 1,
    int PageSize = ListAttendanceDailyQuery.DefaultPageSize)
    : IQuery<PagedResult<AttendanceDailyDto>>
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 500;
    public const int MaxPage = 100_000;
    public const int SearchMaxLength = 100;
}

/// <summary>Counts of the matching processed days by status, for the register's header and a month summary.</summary>
public sealed record GetAttendanceDailySummaryQuery(AttendanceDailyFilter Filter) : IQuery<AttendanceDailySummaryDto>;

/// <summary>
/// Everything about one employee's date (the day drawer of screens 7 and 20): the calendar and shift it
/// resolves to, its punch window, the raw punches inside it, the processed values and its regularization requests.
/// </summary>
public sealed record GetAttendanceDayQuery(Guid EmployeeId, DateOnly Date) : IQuery<Result<AttendanceDayDto>>;

/// <param name="Shift">The shift the day was calculated with.</param>
/// <param name="FirstInLocal">Asia/Dhaka wall-clock time.</param>
/// <param name="ProcessedAtUtc">When its values were last calculated differently.</param>
public sealed record AttendanceDailyDto(
    Guid PublicId,
    EmployeeRef Employee,
    OrgUnitRef Department,
    DateOnly AttendanceDate,
    ShiftRef? Shift,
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
    string? AnomalyNote,
    DateTime ProcessedAtUtc);

/// <param name="Days">Processed days that match.</param>
/// <param name="Late">Days with late-in minutes, whatever their status.</param>
/// <param name="OtMinutes">Raw OT minutes, before approval (Phase 5).</param>
public sealed record AttendanceDailySummaryDto(
    int Days,
    int Present,
    int Absent,
    int HalfDay,
    int OnLeave,
    int WeeklyOff,
    int Holiday,
    int Pending,
    int Late,
    int Anomalies,
    int Regularized,
    int WorkedMinutes,
    int OtMinutes);

/// <param name="DayType">As the calendar resolves the date now.</param>
/// <param name="Shift">The effective shift now: the roster's, else the default.</param>
/// <param name="WindowStartLocal">The punch window whose punches belong to the date, start inclusive.</param>
/// <param name="WindowEndLocal">Exclusive.</param>
/// <param name="IsEmployed">False before the joining date or after separation: such a date is never processed.</param>
/// <param name="Processed">The stored result; null until the date is processed.</param>
public sealed record AttendanceDayDto(
    EmployeeRef Employee,
    DateOnly Date,
    DayType DayType,
    string? HolidayName,
    bool IsRostered,
    ShiftDto? Shift,
    DateTime WindowStartLocal,
    DateTime WindowEndLocal,
    bool IsEmployed,
    AttendanceDailyDto? Processed,
    IReadOnlyList<PunchDto> Punches,
    IReadOnlyList<RegularizationDto> Regularizations);

internal sealed class AttendanceDailyFilterValidator : AbstractValidator<AttendanceDailyFilter>
{
    public AttendanceDailyFilterValidator()
    {
        RuleFor(f => f.FromDate).MustBeScheduleDate();
        RuleFor(f => f.ToDate).MustBeScheduleDate().MustEndWithinRange(f => f.FromDate);
        RuleFor(f => f.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(f => f.DepartmentId).NotEqual(Guid.Empty);
        RuleFor(f => f.Search).MaximumLength(ListAttendanceDailyQuery.SearchMaxLength);
    }
}

internal sealed class ListAttendanceDailyQueryValidator : AbstractValidator<ListAttendanceDailyQuery>
{
    public ListAttendanceDailyQueryValidator()
    {
        RuleFor(q => q.Filter).SetValidator(new AttendanceDailyFilterValidator());
        RuleFor(q => q.Status).IsInEnum();
        RuleFor(q => q.Page).InclusiveBetween(1, ListAttendanceDailyQuery.MaxPage);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListAttendanceDailyQuery.MaxPageSize);
    }
}

internal sealed class GetAttendanceDailySummaryQueryValidator : AbstractValidator<GetAttendanceDailySummaryQuery>
{
    public GetAttendanceDailySummaryQueryValidator()
    {
        RuleFor(q => q.Filter).SetValidator(new AttendanceDailyFilterValidator());
    }
}

internal sealed class GetAttendanceDayQueryValidator : AbstractValidator<GetAttendanceDayQuery>
{
    public GetAttendanceDayQueryValidator()
    {
        RuleFor(q => q.EmployeeId).NotEmpty();
        RuleFor(q => q.Date).MustBeScheduleDate();
    }
}

internal sealed class ListAttendanceDailyQueryHandler(IAttendanceDailyRepository daily, EmployeeScopeResolver scopes)
    : IQueryHandler<ListAttendanceDailyQuery, PagedResult<AttendanceDailyDto>>
{
    public async Task<PagedResult<AttendanceDailyDto>> HandleAsync(ListAttendanceDailyQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var page = await daily.ListAsync(query, scope, cancellationToken);
        return page.Map(row => row.ToDto());
    }
}

internal sealed class GetAttendanceDailySummaryQueryHandler(IAttendanceDailyRepository daily, EmployeeScopeResolver scopes)
    : IQueryHandler<GetAttendanceDailySummaryQuery, AttendanceDailySummaryDto>
{
    public async Task<AttendanceDailySummaryDto> HandleAsync(GetAttendanceDailySummaryQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return await daily.SummarizeAsync(query.Filter, scope, cancellationToken);
    }
}

internal sealed class GetAttendanceDayQueryHandler(
    IEmployeeRepository employees,
    ICalendarRepository calendars,
    IAttendanceDailyRepository daily,
    EmployeeScopeResolver scopes)
    : IQueryHandler<GetAttendanceDayQuery, Result<AttendanceDayDto>>
{
    public async Task<Result<AttendanceDayDto>> HandleAsync(GetAttendanceDayQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var employee = await employees.FindAsync(query.EmployeeId, scope, cancellationToken);
        if (employee is null)
        {
            return EmployeeErrors.NotFound;
        }

        // The window the engine would use: the neighbouring days' shifts trim it (PunchWindow.For).
        var date = query.Date;
        var calendar = new CalendarService(await calendars.LoadAsync([employee.Id], date.AddDays(-1), date.AddDays(1), cancellationToken));
        var day = calendar.GetDay(employee.Id, date);
        var window = PunchWindow.For(
            date,
            day.Shift?.ToTerms(),
            calendar.GetEffectiveShift(employee.Id, date.AddDays(-1))?.ToTerms(),
            calendar.GetEffectiveShift(employee.Id, date.AddDays(1))?.ToTerms());

        var punches = await daily.ListPunchesAsync(employee.Id, window.Start, window.End, cancellationToken);
        var processed = await daily.FindAsync(employee.Id, date, cancellationToken);
        var regularizations = await daily.ListRegularizationsAsync(employee.Id, date, cancellationToken);
        var isEmployed = date >= employee.JoiningDate && (employee.SeparationDate is not { } separated || date <= separated);

        return new AttendanceDayDto(
            employee.ToRef(),
            date,
            day.DayType,
            day.Holiday?.Name,
            day.Roster is not null,
            day.Shift?.ToDto(),
            window.Start,
            window.End,
            isEmployed,
            processed?.ToDto(),
            [.. punches.Select(p => p.ToDto())],
            [.. regularizations.Select(r => r.ToDto())]);
    }
}
