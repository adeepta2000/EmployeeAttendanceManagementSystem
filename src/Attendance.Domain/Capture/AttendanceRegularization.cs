using Attendance.Domain.Common;
using Attendance.Domain.Notifications;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;

namespace Attendance.Domain.Capture;

/// <summary>
/// Persisted as TINYINT (spec §3.2), so never renumber existing members. Zero is deliberately unused.
/// </summary>
public enum RegularizationStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
}

/// <summary>
/// An employee's request to correct a missed or wrong punch on one attendance date (FR-3.5). It is an
/// adjustment record layered over the raw punches (BR-10): approving it never touches a
/// <see cref="PunchLog"/>; processing reads the approved times next to the raw punches instead.
/// </summary>
/// <remarks>
/// The requester can change or cancel it while it is pending. Someone else decides it, never the
/// requester (BR-09). Approval raises <see cref="AttendanceRecalculationRequested"/> for the date (§2.7).
/// </remarks>
public sealed class AttendanceRegularization : BaseEntity, IHasPublicId, ISoftDeletable, IHasDomainEvents
{
    public const int ReasonMaxLength = 500;
    public const int CommentMaxLength = 500;
    public const int AttachmentPathMaxLength = 500;

    private readonly List<IDomainEvent> _domainEvents = [];

    // For EF Core and Raise.
    private AttendanceRegularization()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    /// <summary>The attendance date being corrected; for a night shift, the date it started (BR-12).</summary>
    public DateOnly AttendanceDate { get; private set; }

    /// <summary>The in time the employee says is right, Asia/Dhaka wall-clock; null to leave the in punch alone.</summary>
    public DateTime? RequestedInLocal { get; private set; }

    /// <summary>The out time the employee says is right, Asia/Dhaka wall-clock; null to leave the out punch alone.</summary>
    public DateTime? RequestedOutLocal { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    /// <summary>Supporting document. Uploads aren't built yet, so this stays null.</summary>
    public string? AttachmentPath { get; private set; }

    public RegularizationStatus Status { get; private set; }

    /// <summary>The employee who approved or rejected the request.</summary>
    public long? ApproverId { get; private set; }

    public Employee? Approver { get; private set; }

    /// <summary>When the request was approved or rejected (the spec's name covers both decisions).</summary>
    public DateTime? ApprovedAtUtc { get; private set; }

    public string? ApproverComment { get; private set; }

    /// <summary>Set by attendance processing once it has used the approved times.</summary>
    public bool AppliedToAttendance { get; private set; }

    public bool IsDeleted { get; private set; }

    public bool IsPending => Status == RegularizationStatus.Pending;

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>Raises a pending request for the employee.</summary>
    /// <param name="nowLocal">The current Asia/Dhaka wall-clock time, from the server clock.</param>
    /// <exception cref="ArgumentException">The times break <see cref="RegularizationTimes.FindProblem"/>, or the reason is blank.</exception>
    public static AttendanceRegularization Raise(
        Employee employee,
        DateOnly attendanceDate,
        DateTime? requestedInLocal,
        DateTime? requestedOutLocal,
        string reason,
        DateTime nowLocal)
    {
        var regularization = new AttendanceRegularization
        {
            Employee = employee,
            EmployeeId = employee.Id,
            AttendanceDate = attendanceDate,
            Status = RegularizationStatus.Pending,
        };
        regularization.Apply(requestedInLocal, requestedOutLocal, reason, nowLocal);
        regularization._domainEvents.Add(new RegularizationRaised(regularization.PublicId));
        return regularization;
    }

    /// <summary>The requester changes the requested times or reason; the date is the request's identity.</summary>
    /// <exception cref="InvalidOperationException">The request isn't pending any more.</exception>
    public void Update(DateTime? requestedInLocal, DateTime? requestedOutLocal, string reason, DateTime nowLocal)
    {
        EnsurePending();
        Apply(requestedInLocal, requestedOutLocal, reason, nowLocal);
    }

    /// <summary>The requester withdraws a pending request.</summary>
    /// <exception cref="InvalidOperationException">The request isn't pending any more.</exception>
    public void Cancel()
    {
        EnsurePending();
        Status = RegularizationStatus.Cancelled;
    }

    /// <summary>Approves the request, so processing applies the requested times to the date.</summary>
    /// <exception cref="InvalidOperationException">The request isn't pending, or the approver is the requester (BR-09).</exception>
    public void Approve(Employee approver, DateTime nowUtc, string? comment)
    {
        Decide(approver, nowUtc, comment, RegularizationStatus.Approved);
        _domainEvents.Add(new AttendanceRecalculationRequested(
            [EmployeeId], AttendanceDate, AttendanceDate, RecalculationReason.RegularizationApproved));
    }

    /// <summary>Rejects the request; the raw punches stand as they are.</summary>
    /// <exception cref="InvalidOperationException">The request isn't pending, or the approver is the requester (BR-09).</exception>
    /// <exception cref="ArgumentException">No comment: a rejection says why.</exception>
    public void Reject(Employee approver, DateTime nowUtc, string comment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(comment);
        Decide(approver, nowUtc, comment, RegularizationStatus.Rejected);
    }

    /// <summary>
    /// Processing has laid the approved times over the raw punches. Returns false when it already had; the
    /// flag never goes back, even if a later approved request supersedes this one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request isn't approved.</exception>
    public bool MarkApplied()
    {
        if (Status != RegularizationStatus.Approved)
        {
            throw new InvalidOperationException($"Only an approved request is applied to attendance; this one is {Status}.");
        }

        if (AppliedToAttendance)
        {
            return false;
        }

        AppliedToAttendance = true;
        return true;
    }

    /// <summary>True when <paramref name="employeeId"/> raised this request, so they can't decide it (BR-09).</summary>
    public bool IsRequestedBy(long employeeId) => EmployeeId == employeeId;

    public void ClearDomainEvents() => _domainEvents.Clear();

    private void Decide(Employee approver, DateTime nowUtc, string? comment, RegularizationStatus decision)
    {
        EnsurePending();
        if (IsRequestedBy(approver.Id))
        {
            throw new InvalidOperationException("An employee can't decide their own regularization request (BR-09).");
        }

        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The decision time must be UTC.", nameof(nowUtc));
        }

        if (comment?.Length > CommentMaxLength)
        {
            throw new ArgumentException($"A comment is at most {CommentMaxLength} characters.", nameof(comment));
        }

        Status = decision;
        Approver = approver;
        ApproverId = approver.Id;
        ApprovedAtUtc = nowUtc;
        ApproverComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }

    private void Apply(DateTime? requestedInLocal, DateTime? requestedOutLocal, string reason, DateTime nowLocal)
    {
        if (RegularizationTimes.FindProblem(AttendanceDate, requestedInLocal, requestedOutLocal, nowLocal) is { } problem)
        {
            throw new ArgumentException(problem);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Trim().Length > ReasonMaxLength)
        {
            throw new ArgumentException($"A reason is at most {ReasonMaxLength} characters.", nameof(reason));
        }

        RequestedInLocal = RegularizationTimes.ToWholeMinute(requestedInLocal);
        RequestedOutLocal = RegularizationTimes.ToWholeMinute(requestedOutLocal);
        Reason = reason.Trim();
    }

    private void EnsurePending()
    {
        if (!IsPending)
        {
            throw new InvalidOperationException($"The request is {Status}, not pending.");
        }
    }
}

/// <summary>The rules for the times a regularization asks for, shared by the entity and the request validators.</summary>
public static class RegularizationTimes
{
    /// <summary>The longest span from requested in to requested out.</summary>
    public static readonly TimeSpan MaxSpan = TimeSpan.FromHours(24);

    /// <summary>
    /// Why the requested times can't be accepted for <paramref name="attendanceDate"/>, or null when they can:
    /// <list type="bullet">
    /// <item>at least one of the two is given, and both are Asia/Dhaka wall-clock times (no time zone);</item>
    /// <item>the in time is on the attendance date;</item>
    /// <item>the out time is on the attendance date or the next day, as a night shift ends (BR-12);</item>
    /// <item>out is after in, and at most <see cref="MaxSpan"/> later;</item>
    /// <item>neither is later than <paramref name="nowLocal"/>: a punch that hasn't happened can't be corrected.</item>
    /// </list>
    /// </summary>
    public static string? FindProblem(DateOnly attendanceDate, DateTime? requestedInLocal, DateTime? requestedOutLocal, DateTime nowLocal)
    {
        if (requestedInLocal is null && requestedOutLocal is null)
        {
            return "Give the in time, the out time or both.";
        }

        if (requestedInLocal is { Kind: not DateTimeKind.Unspecified } || requestedOutLocal is { Kind: not DateTimeKind.Unspecified })
        {
            return "Give the times as local Asia/Dhaka times without a time zone, e.g. 2026-11-27T09:00:00.";
        }

        var dayStart = attendanceDate.ToDateTime(TimeOnly.MinValue);
        var nextDayStart = dayStart.AddDays(1);

        if (requestedInLocal is { } inTime && (inTime < dayStart || inTime >= nextDayStart))
        {
            return "The in time must be on the attendance date.";
        }

        if (requestedOutLocal is { } outTime && (outTime <= dayStart || outTime >= nextDayStart.AddDays(1)))
        {
            return "The out time must be on the attendance date or, for a night shift, the next day.";
        }

        if (requestedInLocal is { } start && requestedOutLocal is { } end)
        {
            if (end <= start)
            {
                return "The out time must be after the in time.";
            }

            if (end - start > MaxSpan)
            {
                return $"The out time must be at most {MaxSpan.TotalHours:0} hours after the in time.";
            }
        }

        if (requestedInLocal > nowLocal || requestedOutLocal > nowLocal)
        {
            return "The requested times can't be in the future.";
        }

        return null;
    }

    /// <summary>Drops seconds and fractions: requested times are whole minutes.</summary>
    public static DateTime? ToWholeMinute(DateTime? value) =>
        value is { } time ? new DateTime(time.Year, time.Month, time.Day, time.Hour, time.Minute, 0, time.Kind) : null;
}
