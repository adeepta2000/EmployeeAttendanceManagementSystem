using Attendance.Domain.Capture;
using Attendance.Domain.Leave;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Processing;

/// <summary>A raw punch as processing sees it: its Asia/Dhaka wall-clock time and direction.</summary>
public sealed record RawPunch(DateTime TimeLocal, PunchType Type);

/// <summary>
/// The times of an approved regularization (FR-3.5), Asia/Dhaka wall-clock. It is laid over the raw punches,
/// which are never changed (BR-10): a requested in replaces the raw punches before it, a requested out the
/// raw punches after it, and raw punches in between still count.
/// </summary>
public sealed record RegularizedTimes(DateTime? InLocal, DateTime? OutLocal);

/// <summary>
/// Everything <see cref="AttendanceCalculator"/> needs for one employee-date. Plain values only, so the
/// calculation needs no database and the same input always gives the same result.
/// </summary>
public sealed record AttendanceInput
{
    /// <summary>The date being processed; for a night shift, the date it starts (BR-12).</summary>
    public required DateOnly AttendanceDate { get; init; }

    public required DayType DayType { get; init; }

    /// <summary>The effective shift: the roster's, else the default; null if the employee has neither.</summary>
    public ShiftTerms? Shift { get; init; }

    /// <summary>
    /// Candidate raw punches, in any order and possibly with duplicates. Those outside the window are
    /// ignored, so the caller may pass the punches of the days around the date too.
    /// </summary>
    public IReadOnlyList<RawPunch> Punches { get; init; } = [];

    /// <summary>
    /// The span whose punches belong to the date. Null to use the shift's punch window on its own
    /// (<see cref="PunchWindow.For(DateOnly, ShiftTerms?)"/>); processing passes the window trimmed against
    /// the neighbouring days.
    /// </summary>
    public PunchWindow? Window { get; init; }

    /// <summary>The approved leave on the date, if any.</summary>
    public LeaveDayPortion? Leave { get; init; }

    /// <summary>The approved regularization of the date, if any (the latest one when there are several).</summary>
    public RegularizedTimes? Regularization { get; init; }

    /// <summary>The OT rule for the date's day type; null when no OT is calculated.</summary>
    public OvertimeTerms? Overtime { get; init; }

    /// <summary>
    /// The OT minutes a manager authorized for the date beforehand (FR-5.5); null without an authorization.
    /// Used only when the rule <see cref="OvertimeTerms.RequiresPreApproval"/>: then OT is at most this, and
    /// none without one. It never adds OT the punches don't show (BR-05).
    /// </summary>
    public int? AuthorizedOtMinutes { get; init; }

    /// <summary>
    /// The current Asia/Dhaka wall-clock time. A day whose window hasn't ended yet is
    /// <see cref="AttendanceStatus.Pending"/>.
    /// </summary>
    public required DateTime NowLocal { get; init; }
}

/// <summary>One calculated employee-date (FR-4.2): what becomes an AttendanceDaily row.</summary>
/// <param name="FirstInLocal">The first in punch, to the minute; null without one.</param>
/// <param name="LastOutLocal">The last out punch, to the minute; null without one.</param>
/// <param name="WorkedMinutes">The paired intervals less the part of the break not already taken between them (BR-02).</param>
/// <param name="LateInMinutes">Minutes after the expected start when that is more than the grace (BR-03); otherwise 0.</param>
/// <param name="EarlyOutMinutes">Minutes before the expected end when that is more than the grace; otherwise 0.</param>
/// <param name="OtMinutes">
/// The OT that counts: after the threshold and rounding, limited to the authorized minutes in pre-approved mode
/// (FR-5.5), and recorded in full even above the cap (BR-05 to BR-07).
/// </param>
/// <param name="PunchedOtMinutes">
/// The OT the punches show after the threshold and rounding, before any pre-approval limit. Equal to
/// <paramref name="OtMinutes"/> in auto-calculated mode.
/// </param>
/// <param name="OtMultiplier">The multiplier of the day type's OT rule; 0 without a rule.</param>
/// <param name="OtEquivalentMinutes"><paramref name="OtMinutes"/> times <paramref name="OtMultiplier"/>.</param>
/// <param name="OtExceedsDailyCap">OT above the daily cap: flagged for HR review, never truncated (BR-07).</param>
/// <param name="Leave">The approved leave the day was calculated with.</param>
/// <param name="IsRegularized">An approved regularization was laid over the raw punches.</param>
/// <param name="HasAnomaly">Something HR or the employee should look at, such as a missing out punch.</param>
/// <param name="AnomalyNote">What the anomalies are, in sentences; null without one.</param>
public sealed record AttendanceResult(
    DateOnly AttendanceDate,
    DayType DayType,
    AttendanceStatus Status,
    DateTime? FirstInLocal,
    DateTime? LastOutLocal,
    int WorkedMinutes,
    int LateInMinutes,
    int EarlyOutMinutes,
    int OtMinutes,
    int PunchedOtMinutes,
    decimal OtMultiplier,
    int OtEquivalentMinutes,
    bool OtExceedsDailyCap,
    LeaveDayPortion? Leave,
    bool IsRegularized,
    bool HasAnomaly,
    string? AnomalyNote);
