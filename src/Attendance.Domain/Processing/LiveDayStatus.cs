using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Processing;

/// <summary>Where an employee stands today, before the day is processed (the dashboards' "Today", spec §4.4).</summary>
public enum LiveDayState : byte
{
    /// <summary>A weekly off or holiday without a punch: nobody expects them.</summary>
    Off = 1,

    /// <summary>Approved full-day leave.</summary>
    OnLeave = 2,

    /// <summary>At least one punch in today's window. <see cref="LiveDay.IsLate"/> says whether the first came late.</summary>
    Present = 3,

    /// <summary>Expected, no punch yet, and the start (plus grace) hasn't passed, or there is no shift to tell.</summary>
    NotYetIn = 4,

    /// <summary>Expected, and the start plus grace has passed without a punch.</summary>
    Absent = 5,
}

/// <param name="IsLate">Present, and the first punch came more than the grace after the expected start (BR-03).</param>
public sealed record LiveDay(LiveDayState State, bool IsLate);

/// <summary>
/// Classifies today for one employee from the raw punches so far (pure, spec §2.7). It is a live estimate for the
/// dashboards, not the processed day: processing (<see cref="AttendanceCalculator"/>) decides the paid status once the
/// day's window has closed.
/// </summary>
/// <remarks>
/// Interpretations (decided with the dashboards, not in the spec): any punch in the window makes the employee present,
/// on a weekly off or holiday too; full-day leave wins over punches, as in BR-11; with first-half leave the expected
/// start is mid-shift, as the calculator's BR-03; a working day without a shift can't be late or absent before it is
/// processed, so it stays <see cref="LiveDayState.NotYetIn"/> until a punch.
/// </remarks>
public static class LiveDayStatus
{
    /// <param name="punches">The employee's punches in Asia/Dhaka wall-clock time; any order, any range.</param>
    /// <param name="window">Today's punch window, as processing would compute it.</param>
    /// <param name="leave">Today's approved leave portion, if any.</param>
    /// <param name="nowLocal">The server's clock in Asia/Dhaka time.</param>
    public static LiveDay Classify(
        DayType dayType,
        ShiftTerms? shift,
        PunchWindow window,
        IEnumerable<(DateTime TimeLocal, PunchType Type)> punches,
        LeaveDayPortion? leave,
        DateOnly date,
        DateTime nowLocal)
    {
        if (leave == LeaveDayPortion.Full)
        {
            return new LiveDay(LiveDayState.OnLeave, false);
        }

        var inWindow = punches
            .Where(p => window.Contains(p.TimeLocal) && p.TimeLocal <= nowLocal)
            .OrderBy(p => p.TimeLocal)
            .ToList();

        var expectedStart = shift is null ? (DateTime?)null : ExpectedStart(shift, date, leave);
        if (inWindow.Count > 0)
        {
            // The first in (or undirected) punch; a lone out still shows the employee came.
            var first = inWindow.FirstOrDefault(p => p.Type != PunchType.Out).TimeLocal;
            if (first == default)
            {
                first = inWindow[0].TimeLocal;
            }

            var isLate = dayType == DayType.Working
                && expectedStart is { } start
                && first > start.AddMinutes(shift!.GraceInMinutes);
            return new LiveDay(LiveDayState.Present, isLate);
        }

        if (dayType != DayType.Working)
        {
            return new LiveDay(LiveDayState.Off, false);
        }

        return expectedStart is { } due && nowLocal > due.AddMinutes(shift!.GraceInMinutes)
            ? new LiveDay(LiveDayState.Absent, false)
            : new LiveDay(LiveDayState.NotYetIn, false);
    }

    private static DateTime ExpectedStart(ShiftTerms shift, DateOnly date, LeaveDayPortion? leave)
    {
        var schedule = shift.GetSchedule(date);

        // First half on leave: back at mid-shift.
        return leave == LeaveDayPortion.FirstHalf
            ? schedule.Start.AddMinutes(shift.DurationMinutes / 2)
            : schedule.Start;
    }
}
