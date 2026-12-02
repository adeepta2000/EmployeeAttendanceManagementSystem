namespace Attendance.Domain.Overtime;

/// <summary>
/// How OT minutes are rounded (spec §3.2 OvertimeRules.RoundingMode, FR-5.3). Persisted as TINYINT, so never
/// renumber existing members. Zero is deliberately unused.
/// </summary>
public enum OvertimeRoundingMode : byte
{
    /// <summary>Down to the last whole step: 44 minutes with a 15-minute step is 30.</summary>
    Down = 1,

    /// <summary>To the nearest step, a half step rounding up: 37 minutes with a 15-minute step is 30, 38 is 45.</summary>
    Nearest = 2,
}

/// <summary>
/// The OT rule that applies to one employee-date: the rule for its day type, department and date
/// (FR-5.1 to FR-5.4). The values are configuration, never code.
/// </summary>
/// <param name="Multiplier">What an OT minute is worth on this day type: 1.5 working day, 2.0 weekly off, 2.5 holiday.</param>
/// <param name="MinimumMinutes">
/// On a working day, OT begins this long after the shift ends (BR-05). On a weekly off or holiday, where all
/// worked minutes are OT (BR-06), a day with less worked time than this has no OT.
/// </param>
/// <param name="RoundingMinutes">The rounding step; 0 or 1 means no rounding.</param>
/// <param name="DailyCapMinutes">
/// The most OT one day should have; null for no cap. More than this is still recorded in full, and flagged
/// for HR review (BR-07, FR-5.4).
/// </param>
/// <param name="MonthlyCapMinutes">
/// The most OT one employee should have in a calendar month; null for no cap. Days past it are recorded in full
/// and flagged, like the daily cap (FR-5.4).
/// </param>
/// <param name="RequiresPreApproval">
/// The department's pre-approved mode (FR-5.5): only minutes a manager authorized before the day count, and none
/// without an authorization. Otherwise OT is auto-calculated from the punches.
/// </param>
public sealed record OvertimeTerms(
    decimal Multiplier,
    int MinimumMinutes = 0,
    int RoundingMinutes = 0,
    OvertimeRoundingMode RoundingMode = OvertimeRoundingMode.Down,
    int? DailyCapMinutes = null,
    int? MonthlyCapMinutes = null,
    bool RequiresPreApproval = false)
{
    /// <summary>Rounds raw OT minutes by the rule's step and mode.</summary>
    public int Round(int minutes)
    {
        if (minutes <= 0)
        {
            return 0;
        }

        if (RoundingMinutes <= 1)
        {
            return minutes;
        }

        return RoundingMode switch
        {
            OvertimeRoundingMode.Nearest => (minutes + (RoundingMinutes / 2)) / RoundingMinutes * RoundingMinutes,
            _ => minutes / RoundingMinutes * RoundingMinutes,
        };
    }

    /// <summary>OT minutes times the multiplier, rounded to a whole minute (a half rounds up).</summary>
    public int ToEquivalentMinutes(int minutes) =>
        (int)Math.Round(minutes * Multiplier, MidpointRounding.AwayFromZero);

    public bool ExceedsDailyCap(int minutes) => DailyCapMinutes is { } cap && minutes > cap;

    /// <summary>
    /// The OT minutes that count, from the minutes the punches show past the threshold, before rounding: all of
    /// them in auto-calculated mode; in pre-approved mode at most the authorized minutes, and none without an
    /// authorization (FR-5.5). Rounded last, so the rounding policy applies to what counts.
    /// </summary>
    /// <param name="punchedMinutes">OT minutes from the punches, not yet rounded.</param>
    /// <param name="authorizedMinutes">The minutes authorized for the day; null when there is no authorization.</param>
    public int Count(int punchedMinutes, int? authorizedMinutes) =>
        RequiresPreApproval
            ? Round(Math.Min(punchedMinutes, authorizedMinutes ?? 0))
            : Round(punchedMinutes);
}
