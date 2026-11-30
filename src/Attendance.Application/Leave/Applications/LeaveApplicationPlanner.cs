using Attendance.Application.Common.Interfaces;
using Attendance.Application.Leave.Abstractions;
using Attendance.Application.Scheduling.Abstractions;
using Attendance.Domain.Common;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Domain.Scheduling;

namespace Attendance.Application.Leave.Applications;

/// <summary>
/// Works out what an application would take and every reason it can't be submitted (FR-6.4): the shared core
/// of the submit and its preview, so the preview never promises what the submit then refuses.
/// </summary>
/// <remarks>
/// <para>Order matters for BR-13. The balances are read (and tracked) <em>before</em> the overlap check. Two
/// overlapping submissions racing each other then either see each other's application, or both read the
/// balance before either saved, in which case the second save fails on the balance's concurrency token and the
/// handler checks again. A live day is also unique per employee and date in the database, which catches two
/// applications of different leave types (different balances) taking the same day.</para>
/// </remarks>
internal sealed class LeaveApplicationPlanner(
    ILeaveApplicationRepository applications,
    ILeaveBalanceRepository balances,
    ICalendarRepository calendars,
    IAttendancePeriodLocks periodLocks,
    TimeProvider timeProvider)
{
    /// <param name="hasAttachment">Whether a document comes with it; null when not known yet (a preview).</param>
    public async Task<LeavePlan> PlanAsync(
        Employee employee,
        LeaveType leaveType,
        DateOnly fromDate,
        DateOnly toDate,
        bool isHalfDayStart,
        bool isHalfDayEnd,
        bool? hasAttachment,
        CancellationToken cancellationToken)
    {
        if (LeaveDayCounter.FindRangeProblem(fromDate, toDate, isHalfDayStart, isHalfDayEnd) is { } rangeProblem)
        {
            return LeavePlan.Refused(leaveType, fromDate, toDate, new LeaveProblem(LeaveErrors.InvalidRangeCode, rangeProblem));
        }

        var today = BusinessTime.Today(timeProvider.GetUtcNow().UtcDateTime);
        var calendar = new CalendarService(await calendars.LoadAsync([employee.Id], fromDate, toDate, cancellationToken));
        var count = LeaveDayCounter.Count(fromDate, toDate, isHalfDayStart, isHalfDayEnd, date =>
        {
            var day = calendar.GetDay(employee.Id, date);
            return new LeaveCalendarDay(day.DayType, day.Holiday?.Name);
        });

        var problems = new List<LeaveProblem>();
        if (!leaveType.IsActive)
        {
            problems.Add(new(LeaveErrors.TypeInactiveCode, $"{leaveType.Name} has been retired. Choose another leave type."));
        }

        if (fromDate < employee.JoiningDate || (employee.SeparationDate is { } separated && toDate > separated))
        {
            problems.Add(new(LeaveErrors.OutsideEmploymentCode, "Leave can only be taken while employed: check the dates against the joining or separation date."));
        }

        problems.AddRange(LeavePolicy.FindProblems(leaveType, count, isHalfDayStart, isHalfDayEnd, today, hasAttachment));

        // Balances first, then the overlap check: see the remarks.
        var daysByYear = count.DaysByYear;
        var yearBalances = (await balances.FindAsync(employee.Id, leaveType.Id, [.. daysByYear.Keys], cancellationToken))
            .ToDictionary(b => b.Year);
        foreach (var (year, days) in daysByYear.OrderBy(p => p.Key))
        {
            var balance = yearBalances.GetValueOrDefault(year);
            if (!leaveType.IsPaid)
            {
                continue;
            }

            if (balance is null)
            {
                problems.Add(new(LeaveErrors.NoBalanceCode, $"You have no {leaveType.Name} balance for {year}. Ask HR to set it up."));
            }
            else if (!balance.CanReserve(days, leaveType.IsPaid))
            {
                problems.Add(new(
                    LeaveErrors.InsufficientBalanceCode,
                    $"This takes {days:0.##} days of {leaveType.Name} in {year}, but only {balance.AvailableDays:0.##} are available."));
            }
        }

        if (await applications.FindOverlappingAsync(employee.Id, fromDate, toDate, cancellationToken) is { } overlapping)
        {
            problems.Add(new(
                LeaveErrors.OverlapCode,
                $"Leave overlaps an existing application from {Range(overlapping.FromDate, overlapping.ToDate)}. Cancel that one first, or pick different dates."));
        }

        var locked = await periodLocks.FindLockedDatesAsync(fromDate, toDate, cancellationToken);
        if (locked.Count > 0)
        {
            var error = LeaveErrors.PeriodLocked(locked);
            problems.Add(new(error.Code, error.Message));
        }

        return new LeavePlan(
            leaveType,
            count,
            yearBalances,
            count.TotalDays > 0 && leaveType.IsAttachmentRequiredFor(count.TotalDays),
            problems);
    }

    /// <summary>"12–14 Sep 2026", or "12 Sep 2026" for one day.</summary>
    private static string Range(DateOnly from, DateOnly to) =>
        from == to ? $"{from:d MMM yyyy}"
        : from.Year == to.Year && from.Month == to.Month ? $"{from.Day}–{to:d MMM yyyy}"
        : $"{from:d MMM yyyy}–{to:d MMM yyyy}";
}

/// <summary>The outcome of <see cref="LeaveApplicationPlanner.PlanAsync"/>.</summary>
/// <param name="Count">Null only when the range itself is invalid.</param>
/// <param name="Balances">The tracked balances of the years the days fall in, by year; a year without one is missing.</param>
internal sealed record LeavePlan(
    LeaveType LeaveType,
    LeaveDayCount? Count,
    IReadOnlyDictionary<int, LeaveBalance> Balances,
    bool AttachmentRequired,
    IReadOnlyList<LeaveProblem> Problems)
{
    public bool CanSubmit => Problems.Count == 0;

    public static LeavePlan Refused(LeaveType leaveType, DateOnly from, DateOnly to, LeaveProblem problem) =>
        new(leaveType, null, new Dictionary<int, LeaveBalance>(), false, [problem]);

    public LeavePreviewDto ToPreview(DateOnly fromDate, DateOnly toDate)
    {
        var byYear = Count?.DaysByYear ?? new Dictionary<int, decimal>();
        return new LeavePreviewDto(
            LeaveType.ToRef(),
            fromDate,
            toDate,
            Count?.Days.Count ?? 0,
            Count?.TotalDays ?? 0,
            [.. (Count?.Days ?? []).Select(d => new LeaveApplicationDayDto(d.Date, d.Portion))],
            [.. (Count?.Excluded ?? []).Select(e => new LeaveExcludedDayDto(e.Date, e.DayType, e.HolidayName))],
            [.. byYear.OrderBy(p => p.Key).Select(p => Balances.GetValueOrDefault(p.Key) is { } balance
                ? new LeaveBalanceImpactDto(p.Key, balance.AvailableDays, p.Value, balance.AvailableDays - p.Value)
                : new LeaveBalanceImpactDto(p.Key, null, p.Value, null))],
            AttachmentRequired,
            CanSubmit,
            [.. Problems.Select(p => new LeaveProblemDto(p.Code, p.Message))]);
    }
}
