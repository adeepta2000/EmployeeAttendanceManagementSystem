using Attendance.Domain.Common;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Processing;

/// <summary>
/// The processed attendance of one employee on one date (FR-4.1, spec §3.2): the stored
/// <see cref="AttendanceResult"/> of <see cref="AttendanceCalculator"/>. There is exactly one row per
/// employee and date, live or removed, which is what makes processing idempotent (FR-4.5).
/// </summary>
/// <remarks>
/// Processing writes a row only when the calculated values differ from what is stored, so re-running an
/// unchanged date leaves the row exactly as it was, <see cref="ProcessedAtUtc"/> included.
/// </remarks>
public sealed class AttendanceDaily : BaseEntity, IHasPublicId, ISoftDeletable
{
    public const int AnomalyNoteMaxLength = AttendanceCalculator.AnomalyNoteMaxLength;
    public const int ProcessedByMaxLength = 100;

    /// <summary>The <see cref="ProcessedBy"/> of scheduled and event-driven runs.</summary>
    public const string SystemActor = "system";

    // For EF Core and Create.
    private AttendanceDaily()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    /// <summary>For a night shift, the date it started (BR-12).</summary>
    public DateOnly AttendanceDate { get; private set; }

    /// <summary>The effective shift the day was calculated with; null if there was none.</summary>
    public long? ShiftId { get; private set; }

    public Shift? Shift { get; private set; }

    public DayType DayType { get; private set; }

    public AttendanceStatus Status { get; private set; }

    public DateTime? FirstInLocal { get; private set; }

    public DateTime? LastOutLocal { get; private set; }

    public int WorkedMinutes { get; private set; }

    public int LateInMinutes { get; private set; }

    public int EarlyOutMinutes { get; private set; }

    /// <summary>
    /// The OT that counts, after threshold and rounding (BR-05, BR-06) and, in pre-approved mode, the authorized
    /// limit (FR-5.5); before any approval. The day's <see cref="Overtime.OvertimeRecord"/> holds the rest.
    /// </summary>
    public int OtMinutes { get; private set; }

    /// <summary>The approved leave application covering the date, if any (FR-6.6).</summary>
    public long? LeaveApplicationId { get; private set; }

    public LeaveApplication? LeaveApplication { get; private set; }

    public bool IsRegularized { get; private set; }

    public bool HasAnomaly { get; private set; }

    public string? AnomalyNote { get; private set; }

    /// <summary>When the stored values were last calculated differently from before.</summary>
    public DateTime ProcessedAtUtc { get; private set; }

    /// <summary><see cref="SystemActor"/>, or the PublicId of the user who ran processing by hand.</summary>
    public string ProcessedBy { get; private set; } = SystemActor;

    /// <summary>Set when the date falls outside the employee's employment, e.g. after a joining date moved.</summary>
    public bool IsDeleted { get; private set; }

    /// <param name="processedAtUtc">The server's clock, UTC.</param>
    /// <exception cref="ArgumentException">The time isn't UTC, or <paramref name="processedBy"/> is blank or too long.</exception>
    /// <param name="leaveApplicationId">The approved leave application covering the date, if any.</param>
    public static AttendanceDaily Create(
        long employeeId, long? shiftId, AttendanceResult result, DateTime processedAtUtc, string processedBy, long? leaveApplicationId = null)
    {
        var daily = new AttendanceDaily { EmployeeId = employeeId, AttendanceDate = result.AttendanceDate };
        daily.Write(shiftId, leaveApplicationId, result, processedAtUtc, processedBy);
        return daily;
    }

    /// <summary>
    /// Stores a new calculation of the same date, or restores a removed row with it. Returns false, changing
    /// nothing, when the row is live and already holds exactly these values.
    /// </summary>
    /// <exception cref="ArgumentException">The result is for another date, the time isn't UTC, or <paramref name="processedBy"/> is invalid.</exception>
    public bool Apply(
        long? shiftId, AttendanceResult result, DateTime processedAtUtc, string processedBy, long? leaveApplicationId = null)
    {
        if (result.AttendanceDate != AttendanceDate)
        {
            throw new ArgumentException($"The result is for {result.AttendanceDate:yyyy-MM-dd}, not {AttendanceDate:yyyy-MM-dd}.", nameof(result));
        }

        if (!IsDeleted && Matches(shiftId, leaveApplicationId, result))
        {
            return false;
        }

        Write(shiftId, leaveApplicationId, result, processedAtUtc, processedBy);
        IsDeleted = false;
        return true;
    }

    /// <summary>Removes (soft-deletes) the row; false if it was already removed.</summary>
    public bool Remove()
    {
        if (IsDeleted)
        {
            return false;
        }

        IsDeleted = true;
        return true;
    }

    private bool Matches(long? shiftId, long? leaveApplicationId, AttendanceResult result) =>
        ShiftId == shiftId
        && LeaveApplicationId == leaveApplicationId
        && DayType == result.DayType
        && Status == result.Status
        && FirstInLocal == result.FirstInLocal
        && LastOutLocal == result.LastOutLocal
        && WorkedMinutes == result.WorkedMinutes
        && LateInMinutes == result.LateInMinutes
        && EarlyOutMinutes == result.EarlyOutMinutes
        && OtMinutes == result.OtMinutes
        && IsRegularized == result.IsRegularized
        && HasAnomaly == result.HasAnomaly
        && AnomalyNote == result.AnomalyNote;

    private void Write(long? shiftId, long? leaveApplicationId, AttendanceResult result, DateTime processedAtUtc, string processedBy)
    {
        if (processedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The processing time must be UTC.", nameof(processedAtUtc));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(processedBy);
        if (processedBy.Length > ProcessedByMaxLength)
        {
            throw new ArgumentException($"ProcessedBy is at most {ProcessedByMaxLength} characters.", nameof(processedBy));
        }

        ShiftId = shiftId;
        LeaveApplicationId = leaveApplicationId;
        DayType = result.DayType;
        Status = result.Status;
        FirstInLocal = result.FirstInLocal;
        LastOutLocal = result.LastOutLocal;
        WorkedMinutes = result.WorkedMinutes;
        LateInMinutes = result.LateInMinutes;
        EarlyOutMinutes = result.EarlyOutMinutes;
        OtMinutes = result.OtMinutes;
        IsRegularized = result.IsRegularized;
        HasAnomaly = result.HasAnomaly;
        AnomalyNote = result.AnomalyNote;
        ProcessedAtUtc = processedAtUtc;
        ProcessedBy = processedBy;
    }
}
