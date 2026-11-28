using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Processing;

/// <summary>
/// The span of Asia/Dhaka wall-clock time whose punches belong to one attendance date, from
/// <see cref="Start"/> inclusive to <see cref="End"/> exclusive. A day is closed once its window has ended.
/// </summary>
/// <remarks>
/// With a shift it is the shift's punch window: from <see cref="ShiftTerms.PunchWindowBeforeMinutes"/> before
/// the start to <see cref="ShiftTerms.PunchWindowAfterMinutes"/> after the end, so a night shift's window runs
/// into the next day and its punches still belong to the date it started (BR-12). Without a shift it is the
/// calendar day.
/// </remarks>
public sealed record PunchWindow(DateTime Start, DateTime End)
{
    /// <summary>Whether a punch at <paramref name="timeLocal"/> falls in the window.</summary>
    public bool Contains(DateTime timeLocal) => timeLocal >= Start && timeLocal < End;

    /// <summary>The window of <paramref name="date"/> on its own, ignoring the days around it.</summary>
    public static PunchWindow For(DateOnly date, ShiftTerms? shift)
    {
        if (shift is null)
        {
            var dayStart = date.ToDateTime(TimeOnly.MinValue);
            return new PunchWindow(dayStart, dayStart.AddDays(1));
        }

        var schedule = shift.GetSchedule(date);

        // PunchWindowEnd is the last minute still attributed to the shift, so the exclusive end is a minute later.
        return new PunchWindow(schedule.PunchWindowStart, schedule.PunchWindowEnd.AddMinutes(1));
    }

    /// <summary>
    /// The window of <paramref name="date"/>, trimmed where it overlaps the previous or next day's so that
    /// every punch belongs to exactly one date. Where two shifts' windows overlap (a night shift's late window
    /// running into the next morning's early one), the boundary is halfway between the first shift's end and
    /// the second one's start. A day without a shift gives way to a neighbour that has one.
    /// </summary>
    /// <param name="previousDayShift">The effective shift of the day before; null if it has none.</param>
    /// <param name="nextDayShift">The effective shift of the day after; null if it has none.</param>
    public static PunchWindow For(DateOnly date, ShiftTerms? shift, ShiftTerms? previousDayShift, ShiftTerms? nextDayShift)
    {
        var previousDate = date.AddDays(-1);
        var nextDate = date.AddDays(1);

        var own = For(date, shift);
        var previous = For(previousDate, previousDayShift);
        var next = For(nextDate, nextDayShift);

        var start = previous.End > own.Start
            ? Boundary(previousDate, previousDayShift, previous, date, shift, own)
            : own.Start;
        var end = own.End > next.Start
            ? Boundary(date, shift, own, nextDate, nextDayShift, next)
            : own.End;

        return new PunchWindow(start, end < start ? start : end);
    }

    private static DateTime Boundary(
        DateOnly earlierDate, ShiftTerms? earlierShift, PunchWindow earlier,
        DateOnly laterDate, ShiftTerms? laterShift, PunchWindow later)
    {
        if (earlierShift is null)
        {
            return later.Start;
        }

        if (laterShift is null)
        {
            return earlier.End;
        }

        var earlierEnd = earlierShift.GetSchedule(earlierDate).End;
        var laterStart = laterShift.GetSchedule(laterDate).Start;
        var midpoint = earlierEnd + ((laterStart - earlierEnd) / 2);
        midpoint = new DateTime(midpoint.Ticks - (midpoint.Ticks % TimeSpan.TicksPerMinute), midpoint.Kind);

        return midpoint < later.Start ? later.Start
            : midpoint > earlier.End ? earlier.End
            : midpoint;
    }
}
