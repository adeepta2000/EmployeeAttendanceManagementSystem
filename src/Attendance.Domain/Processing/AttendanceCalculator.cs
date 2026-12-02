using System.Globalization;
using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Processing;

/// <summary>
/// Turns one employee-date's punches, shift, day type, leave, regularization and OT rule into its daily
/// attendance (FR-4.1, FR-4.2, spec §2.7). A pure function: no database, no clock, no I/O, so the same input
/// always gives the same result and processing a date twice changes nothing (FR-4.5).
/// </summary>
/// <remarks>
/// <para>The steps, in order:</para>
/// <list type="number">
/// <item>Keep the punches inside the date's window, each cut to its minute (seconds never count).</item>
/// <item>Lay an approved regularization over them (BR-10).</item>
/// <item>Drop duplicates: a punch within <see cref="DuplicatePunchMinutes"/> of the one before it, in the same
/// direction (or with an unknown one).</item>
/// <item>Pair in and out punches in time order. A punch of unknown direction is an in when the employee is
/// out and an out when they are in. A second in while already in is a duplicate tap; a second out after a
/// pair moves that pair's end (the last out counts).</item>
/// <item>Worked minutes (BR-02), late-in (BR-03), early-out, status (BR-01, BR-04, BR-11) and OT (BR-05 to
/// BR-07), each from the pairs.</item>
/// </list>
/// </remarks>
public static class AttendanceCalculator
{
    /// <summary>A punch this close to the previous one in the same direction is the same punch tapped twice.</summary>
    public const int DuplicatePunchMinutes = 2;

    /// <summary>The longest anomaly note stored (spec §3.2 AttendanceDaily.AnomalyNote).</summary>
    public const int AnomalyNoteMaxLength = 300;

    public static AttendanceResult Calculate(AttendanceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var date = input.AttendanceDate;
        var shift = input.Shift;
        var schedule = shift?.GetSchedule(date);
        var window = input.Window ?? PunchWindow.For(date, shift);
        var isClosed = input.NowLocal >= window.End;
        var anomalies = new List<string>();

        var punches = Deduplicate(Overlay(
            input.Punches.Select(p => new Punch(ToMinute(p.TimeLocal), p.Type)).Where(p => window.Contains(p.Time)),
            input.Regularization));
        var pairing = Pair(punches);

        if (isClosed && pairing.OpenIn is { } openIn)
        {
            anomalies.Add($"In punch at {Describe(openIn, date)} has no out punch.");
        }

        if (isClosed && pairing.Pairs.Count == 0 && pairing.OrphanOut is { } orphanOut)
        {
            anomalies.Add($"Out punch at {Describe(orphanOut, date)} has no in punch.");
        }

        var workedMinutes = WorkedMinutes(pairing.Pairs, shift?.BreakMinutes ?? 0);
        var firstIn = pairing.Pairs.Count > 0 ? pairing.Pairs[0].In : pairing.OpenIn;
        var lastOut = pairing.Pairs.Count > 0 ? pairing.Pairs[^1].Out : pairing.OpenIn is null ? pairing.OrphanOut : null;

        var leave = input.Leave;
        var isWorkingDay = input.DayType == DayType.Working;
        var (lateIn, earlyOut) = isWorkingDay && schedule is not null && shift is not null && leave != LeaveDayPortion.Full
            ? LateAndEarly(shift, schedule, leave, firstIn, lastOut)
            : (0, 0);

        if (isWorkingDay && shift is null)
        {
            anomalies.Add("No shift is assigned, so late-in, early-out and overtime can't be worked out.");
        }

        if (isWorkingDay && leave == LeaveDayPortion.Full && punches.Count > 0)
        {
            anomalies.Add("Punched on a day of full-day leave.");
        }

        var punchedOt = OvertimeMinutes(input, schedule, pairing.Pairs, workedMinutes);
        var rule = input.Overtime;
        var otMinutes = rule?.Count(punchedOt, input.AuthorizedOtMinutes) ?? 0;

        var status = Status(input, isClosed, punches.Count > 0, pairing.Pairs.Count > 0, workedMinutes);
        var note = anomalies.Count == 0 ? null : Truncate(string.Join(" ", anomalies), AnomalyNoteMaxLength);

        return new AttendanceResult(
            date,
            input.DayType,
            status,
            firstIn,
            lastOut,
            workedMinutes,
            lateIn,
            earlyOut,
            otMinutes,
            rule?.Round(punchedOt) ?? 0,
            rule?.Multiplier ?? 0m,
            rule?.ToEquivalentMinutes(otMinutes) ?? 0,
            rule?.ExceedsDailyCap(otMinutes) ?? false,
            leave,
            input.Regularization is not null,
            note is not null,
            note);
    }

    private static AttendanceStatus Status(AttendanceInput input, bool isClosed, bool hasPunches, bool hasPairs, int workedMinutes)
    {
        if (!isClosed)
        {
            return AttendanceStatus.Pending;
        }

        switch (input.DayType)
        {
            case DayType.Holiday:
                return AttendanceStatus.Holiday;
            case DayType.WeeklyOff:
                return AttendanceStatus.WeeklyOff;
        }

        switch (input.Leave)
        {
            case LeaveDayPortion.Full:
                return AttendanceStatus.OnLeave;

            // BR-11: half a day of leave plus attendance in the other half is one full paid day; without any
            // attendance only the leave half is paid.
            case LeaveDayPortion.FirstHalf or LeaveDayPortion.SecondHalf:
                return hasPunches ? AttendanceStatus.Present : AttendanceStatus.HalfDay;
        }

        if (!hasPunches)
        {
            return AttendanceStatus.Absent; // BR-01
        }

        // Punches without a complete pair: the employee came, but the worked time is unknown until the missing
        // punch is regularized. BR-01 makes a day absent only when it has no punch at all, so it is Present,
        // with the anomaly recorded.
        if (!hasPairs)
        {
            return AttendanceStatus.Present;
        }

        var threshold = input.Shift?.HalfDayThresholdMinutes ?? 0;
        return workedMinutes < threshold ? AttendanceStatus.HalfDay : AttendanceStatus.Present; // BR-04
    }

    /// <summary>
    /// BR-02: the sum of the paired intervals, less the break. Time already spent out between pairs counts
    /// towards the break, so with one pair this is (last out − first in) − break, and an employee who punches
    /// out for lunch isn't charged the break twice.
    /// </summary>
    private static int WorkedMinutes(IReadOnlyList<(DateTime In, DateTime Out)> pairs, int breakMinutes)
    {
        if (pairs.Count == 0)
        {
            return 0;
        }

        var paired = pairs.Sum(p => Minutes(p.Out - p.In));
        var gaps = 0;
        for (var i = 1; i < pairs.Count; i++)
        {
            gaps += Minutes(pairs[i].In - pairs[i - 1].Out);
        }

        var deduction = Math.Max(0, breakMinutes - gaps);
        return Math.Max(0, paired - deduction);
    }

    /// <summary>
    /// BR-03 and its early-out counterpart. Lateness is counted in full from the expected start, but only once
    /// it is more than the grace: 10 minutes late with a 10-minute grace is on time, 11 minutes is 11 late.
    /// With half-day leave the employee is expected at, or may leave at, the middle of the shift.
    /// </summary>
    private static (int LateIn, int EarlyOut) LateAndEarly(
        ShiftTerms shift, ShiftSchedule schedule, LeaveDayPortion? leave, DateTime? firstIn, DateTime? lastOut)
    {
        var middle = schedule.Start.AddMinutes(shift.DurationMinutes / 2);
        var expectedStart = leave == LeaveDayPortion.FirstHalf ? middle : schedule.Start;
        var expectedEnd = leave == LeaveDayPortion.SecondHalf ? middle : schedule.End;

        var late = firstIn is { } inTime ? Minutes(inTime - expectedStart) : 0;
        var early = lastOut is { } outTime ? Minutes(expectedEnd - outTime) : 0;

        return (late > shift.GraceInMinutes ? late : 0, early > shift.GraceOutMinutes ? early : 0);
    }

    /// <summary>
    /// OT from punches only, never from declared hours (BR-05), before rounding. On a working day it is the
    /// paired time after the shift's end plus the rule's minimum. On a weekly off or holiday all worked minutes
    /// are OT (BR-06), provided there are at least the minimum. The rule then limits it to what was authorized
    /// (pre-approved mode) and rounds it (<see cref="OvertimeTerms.Count"/>); it is never truncated at a cap (BR-07).
    /// </summary>
    private static int OvertimeMinutes(
        AttendanceInput input, ShiftSchedule? schedule, IReadOnlyList<(DateTime In, DateTime Out)> pairs, int workedMinutes)
    {
        if (input.Overtime is not { } rule || pairs.Count == 0)
        {
            return 0;
        }

        if (input.DayType is DayType.WeeklyOff or DayType.Holiday)
        {
            return workedMinutes >= rule.MinimumMinutes ? workedMinutes : 0;
        }

        if (schedule is null || input.Leave == LeaveDayPortion.Full)
        {
            return 0;
        }

        var otStart = schedule.End.AddMinutes(rule.MinimumMinutes);
        return pairs.Sum(p => p.Out > otStart ? Minutes(p.Out - (p.In > otStart ? p.In : otStart)) : 0);
    }

    /// <summary>
    /// BR-10: a regularization overlays the raw punches without changing them. A requested in replaces the
    /// punches before it (and at the same minute), a requested out those after it; the ones between stay.
    /// </summary>
    private static IEnumerable<Punch> Overlay(IEnumerable<Punch> raw, RegularizedTimes? regularization)
    {
        if (regularization is null)
        {
            return raw;
        }

        var inTime = regularization.InLocal is { } i ? ToMinute(i) : (DateTime?)null;
        var outTime = regularization.OutLocal is { } o ? ToMinute(o) : (DateTime?)null;

        var kept = raw.Where(p => (inTime is null || p.Time > inTime) && (outTime is null || p.Time < outTime)).ToList();
        if (inTime is { } requestedIn)
        {
            kept.Add(new Punch(requestedIn, PunchType.In));
        }

        if (outTime is { } requestedOut)
        {
            kept.Add(new Punch(requestedOut, PunchType.Out));
        }

        return kept;
    }

    /// <summary>
    /// Time order (ties broken by direction, so the input order never matters), then drops a punch within
    /// <see cref="DuplicatePunchMinutes"/> of the previous one when the directions agree or either is unknown.
    /// The earlier punch stays, except after an out, where the later one does (the last out counts).
    /// </summary>
    private static List<Punch> Deduplicate(IEnumerable<Punch> punches)
    {
        var kept = new List<Punch>();
        foreach (var punch in punches.OrderBy(p => p.Time).ThenBy(p => p.Type))
        {
            if (kept.Count > 0)
            {
                var previous = kept[^1];
                var agrees = previous.Type == punch.Type || previous.Type == PunchType.Unknown || punch.Type == PunchType.Unknown;
                if (agrees && Minutes(punch.Time - previous.Time) <= DuplicatePunchMinutes)
                {
                    kept[^1] = (previous.Type, punch.Type) switch
                    {
                        (PunchType.Out, _) => punch with { Type = PunchType.Out },
                        (PunchType.Unknown, not PunchType.Unknown) => previous with { Type = punch.Type },
                        _ => previous,
                    };
                    continue;
                }
            }

            kept.Add(punch);
        }

        return kept;
    }

    private static Pairing Pair(IReadOnlyList<Punch> punches)
    {
        var pairs = new List<(DateTime In, DateTime Out)>();
        DateTime? open = null;
        DateTime? orphanOut = null;

        foreach (var punch in punches)
        {
            var type = punch.Type == PunchType.Unknown
                ? open is null ? PunchType.In : PunchType.Out
                : punch.Type;

            if (type == PunchType.In)
            {
                // A second in while already in is a duplicate tap: the first in stands.
                open ??= punch.Time;
                continue;
            }

            if (open is { } inTime)
            {
                pairs.Add((inTime, punch.Time));
                open = null;
            }
            else if (pairs.Count > 0)
            {
                // A second out after a pair: the last out counts.
                pairs[^1] = (pairs[^1].In, punch.Time);
            }
            else
            {
                orphanOut = punch.Time;
            }
        }

        return new Pairing(pairs, open, orphanOut);
    }

    private static DateTime ToMinute(DateTime time) =>
        new(time.Ticks - (time.Ticks % TimeSpan.TicksPerMinute), time.Kind);

    private static int Minutes(TimeSpan span) => (int)span.TotalMinutes;

    private static string Describe(DateTime time, DateOnly date) =>
        DateOnly.FromDateTime(time) == date
            ? time.ToString("HH:mm", CultureInfo.InvariantCulture)
            : time.ToString("HH:mm 'on' d MMM", CultureInfo.InvariantCulture);

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : string.Concat(text.AsSpan(0, maxLength - 1), "…");

    private sealed record Punch(DateTime Time, PunchType Type);

    /// <param name="OpenIn">An in punch left without an out at the end of the day.</param>
    /// <param name="OrphanOut">The last out punch that came before any in.</param>
    private sealed record Pairing(IReadOnlyList<(DateTime In, DateTime Out)> Pairs, DateTime? OpenIn, DateTime? OrphanOut);
}
