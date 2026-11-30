using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Leave;

/// <summary>
/// Counts the days a leave application takes (FR-6.3, FR-6.4): one entry per calendar day of the range
/// that is a working day for the employee; weekly offs and holidays inside the range are excluded and cost
/// nothing. Pure: the caller resolves each date's day type from the employee's calendar.
/// </summary>
/// <remarks>
/// A half day on the first day means the leave starts at mid-shift (<see cref="LeaveDayPortion.SecondHalf"/>);
/// on the last day, that the employee is back at mid-shift (<see cref="LeaveDayPortion.FirstHalf"/>). On a
/// one-day application exactly one of the two may be set, and it says which half is taken. A half-day flag
/// on a day that is excluded changes nothing here; <see cref="LeavePolicy"/> refuses it.
/// </remarks>
public static class LeaveDayCounter
{
    public const decimal HalfDay = 0.5m;

    /// <summary>The longest range one application may cover.</summary>
    public const int MaxRangeDays = 366;

    /// <param name="dayOf">The employee's calendar for each date of the range.</param>
    /// <exception cref="ArgumentException">The range is empty or too long, or a one-day application sets both half-day flags.</exception>
    public static LeaveDayCount Count(
        DateOnly fromDate,
        DateOnly toDate,
        bool isHalfDayStart,
        bool isHalfDayEnd,
        Func<DateOnly, LeaveCalendarDay> dayOf)
    {
        ArgumentNullException.ThrowIfNull(dayOf);
        if (FindRangeProblem(fromDate, toDate, isHalfDayStart, isHalfDayEnd) is { } problem)
        {
            throw new ArgumentException(problem);
        }

        var days = new List<LeaveDay>();
        var excluded = new List<ExcludedLeaveDay>();

        for (var date = fromDate; date <= toDate; date = date.AddDays(1))
        {
            var day = dayOf(date);
            if (day.DayType != DayType.Working)
            {
                excluded.Add(new ExcludedLeaveDay(date, day.DayType, day.HolidayName));
                continue;
            }

            var portion = date == fromDate && isHalfDayStart ? LeaveDayPortion.SecondHalf
                : date == toDate && isHalfDayEnd ? LeaveDayPortion.FirstHalf
                : LeaveDayPortion.Full;
            days.Add(new LeaveDay(date, portion));
        }

        return new LeaveDayCount(fromDate, toDate, days, excluded);
    }

    /// <summary>Why the range can't be counted, or null when it can.</summary>
    public static string? FindRangeProblem(DateOnly fromDate, DateOnly toDate, bool isHalfDayStart, bool isHalfDayEnd)
    {
        if (toDate < fromDate)
        {
            return "The last day must be on or after the first day.";
        }

        if (toDate.DayNumber - fromDate.DayNumber + 1 > MaxRangeDays)
        {
            return $"One application can cover at most {MaxRangeDays} days.";
        }

        if (fromDate == toDate && isHalfDayStart && isHalfDayEnd)
        {
            return "A one-day application is a half day in the morning or the afternoon, not both: tick one, or neither for a full day.";
        }

        return null;
    }

    /// <summary>How much of a day a portion is.</summary>
    public static decimal Days(LeaveDayPortion portion) => portion == LeaveDayPortion.Full ? 1m : HalfDay;
}

/// <summary>What the employee's calendar says about one date.</summary>
/// <param name="HolidayName">The holiday that makes it a <see cref="DayType.Holiday"/>, if any.</param>
public sealed record LeaveCalendarDay(DayType DayType, string? HolidayName = null)
{
    public static LeaveCalendarDay Working { get; } = new(DayType.Working);
}

/// <summary>A day the leave takes.</summary>
public sealed record LeaveDay(DateOnly Date, LeaveDayPortion Portion)
{
    public decimal Days => LeaveDayCounter.Days(Portion);
}

/// <summary>A date in the range that the leave doesn't take, and why.</summary>
public sealed record ExcludedLeaveDay(DateOnly Date, DayType DayType, string? HolidayName);

/// <summary>The result of <see cref="LeaveDayCounter.Count"/>.</summary>
/// <param name="Days">The working days taken, in date order, each full or half.</param>
/// <param name="Excluded">The weekly offs and holidays in the range, in date order.</param>
public sealed record LeaveDayCount(
    DateOnly FromDate,
    DateOnly ToDate,
    IReadOnlyList<LeaveDay> Days,
    IReadOnlyList<ExcludedLeaveDay> Excluded)
{
    /// <summary>The days the application costs: full days count 1, half days 0.5.</summary>
    public decimal TotalDays => Days.Sum(d => d.Days);

    /// <summary>The days per calendar year, for balances kept per year (FR-6.2).</summary>
    public IReadOnlyDictionary<int, decimal> DaysByYear =>
        Days.GroupBy(d => d.Date.Year).ToDictionary(g => g.Key, g => g.Sum(d => d.Days));

    /// <summary>True when the first calendar day of the range is a weekly off or holiday.</summary>
    public bool FirstDayExcluded => Excluded.Any(e => e.Date == FromDate);

    /// <summary>True when the last calendar day of the range is a weekly off or holiday.</summary>
    public bool LastDayExcluded => Excluded.Any(e => e.Date == ToDate);
}
