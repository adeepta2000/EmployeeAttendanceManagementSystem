namespace Attendance.Domain.Scheduling;

/// <summary>
/// The rules of a <see cref="Shift"/> as a plain value, which is what attendance processing works with
/// (spec §2.7). Times are Asia/Dhaka wall-clock times; a shift that ends earlier in the day than it starts
/// runs into the next day and belongs to the date it starts on (BR-12).
/// </summary>
public sealed record ShiftTerms(
    TimeOnly StartTime,
    TimeOnly EndTime,
    int BreakMinutes = 0,
    int GraceInMinutes = 0,
    int GraceOutMinutes = 0,
    int HalfDayThresholdMinutes = 0,
    int FullDayMinutes = 0,
    int PunchWindowBeforeMinutes = 0,
    int PunchWindowAfterMinutes = 0)
{
    /// <summary>Scheduled length from start to end, breaks included.</summary>
    // TimeOnly subtraction wraps past midnight: 06:00 - 22:00 is 8 hours.
    public int DurationMinutes => (int)(EndTime - StartTime).TotalMinutes;

    public bool CrossesMidnight => EndTime < StartTime;

    public static ShiftTerms From(Shift shift) => new(
        shift.StartTime,
        shift.EndTime,
        shift.BreakMinutes,
        shift.GraceInMinutes,
        shift.GraceOutMinutes,
        shift.HalfDayThresholdMinutes,
        shift.FullDayMinutes,
        shift.PunchWindowBeforeMinutes,
        shift.PunchWindowAfterMinutes);

    /// <summary>
    /// The shift placed on <paramref name="shiftDate"/>, the date it starts on. A night shift's end and
    /// punch window run into the next day but still belong to <paramref name="shiftDate"/> (BR-12).
    /// </summary>
    public ShiftSchedule GetSchedule(DateOnly shiftDate)
    {
        // Asia/Dhaka has had no daylight saving since 2009, so wall-clock minutes add up exactly.
        var start = shiftDate.ToDateTime(StartTime);
        var end = start.AddMinutes(DurationMinutes);
        return new ShiftSchedule(
            shiftDate,
            start,
            end,
            start.AddMinutes(-PunchWindowBeforeMinutes),
            end.AddMinutes(PunchWindowAfterMinutes));
    }
}
