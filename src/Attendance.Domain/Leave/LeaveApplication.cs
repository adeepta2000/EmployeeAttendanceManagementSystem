using Attendance.Domain.Common;
using Attendance.Domain.Notifications;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;

namespace Attendance.Domain.Leave;

/// <summary>
/// Persisted as TINYINT (spec §3.2), so never renumber existing members. Zero is deliberately unused.
/// </summary>
public enum LeaveApplicationStatus : byte
{
    /// <summary>In the spec's list; applications are submitted straight away, so nothing is stored as a draft yet.</summary>
    Draft = 1,

    /// <summary>Submitted; waiting for the reporting manager (approval level 1). Its days are reserved (BR-13).</summary>
    Pending = 2,

    /// <summary>The manager approved; waiting for HR (approval level 2, FR-6.5). Its days are still reserved.</summary>
    ManagerApproved = 3,

    /// <summary>Finally approved: its days are taken and its dates are OnLeave (FR-6.6).</summary>
    Approved = 4,

    Rejected = 5,

    Cancelled = 6,
}

/// <summary>The steps of the approval workflow (FR-6.5). Persisted as TINYINT.</summary>
public enum LeaveApprovalLevel : byte
{
    /// <summary>The reporting manager, or anyone else holding leave.approve with the employee in scope.</summary>
    Manager = 1,

    /// <summary>HR: leave.approve with company-wide scope. Only for leave types that ask for it.</summary>
    Hr = 2,
}

/// <summary>What an approver decided at their level. Persisted as TINYINT.</summary>
public enum LeaveApprovalDecision : byte
{
    Approved = 1,
    Rejected = 2,
}

/// <summary>
/// An employee's application for leave (FR-6.3): a date range with optional half days at either end, a
/// reason and an optional attachment. Its <see cref="Days"/> are the working days it takes, one row per date
/// (weekly offs and holidays excluded), which attendance processing joins to (FR-6.6).
/// </summary>
/// <remarks>
/// <para>Workflow (FR-6.5): Pending → (manager) → Approved, or, for a leave type that requires HR,
/// Pending → (manager) → ManagerApproved → (HR) → Approved. Any approver may reject instead. Nobody decides
/// their own application at any level (BR-09), and the two levels are two different people.</para>
/// <para>The entity records the workflow and raises the recalculation events; the balance moves of BR-13
/// (reserve on submit, take on approval, give back on rejection or cancellation) are made by the handlers on
/// <see cref="LeaveBalance"/>, in the same save.</para>
/// <para><see cref="RequiresHrApproval"/> is copied from the leave type at submission, so a policy change
/// doesn't change the path of an application already in flight.</para>
/// </remarks>
public sealed class LeaveApplication : BaseEntity, IHasPublicId, ISoftDeletable, IHasDomainEvents
{
    public const int ReasonMaxLength = 1000;
    public const int CommentMaxLength = 500;
    public const int AttachmentPathMaxLength = 500;

    private readonly List<IDomainEvent> _domainEvents = [];
    private readonly List<LeaveApplicationDay> _days = [];
    private readonly List<LeaveApproval> _approvals = [];

    // For EF Core and Submit.
    private LeaveApplication()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    public long LeaveTypeId { get; private set; }

    public LeaveType LeaveType { get; private set; } = null!;

    public DateOnly FromDate { get; private set; }

    public DateOnly ToDate { get; private set; }

    /// <summary>The days it takes: working days only, half days counting 0.5.</summary>
    public decimal TotalDays { get; private set; }

    /// <summary>The leave starts at mid-shift on <see cref="FromDate"/>.</summary>
    public bool IsHalfDayStart { get; private set; }

    /// <summary>The employee is back at mid-shift on <see cref="ToDate"/>.</summary>
    public bool IsHalfDayEnd { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    /// <summary>Where the supporting document is stored, under a generated name; null without one.</summary>
    public string? AttachmentPath { get; private set; }

    public bool HasAttachment => AttachmentPath is not null;

    public LeaveApplicationStatus Status { get; private set; }

    /// <summary>Whether HR approves after the manager: the leave type's rule when it was submitted.</summary>
    public bool RequiresHrApproval { get; private set; }

    public DateTime AppliedAtUtc { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    public string? CancelReason { get; private set; }

    public bool IsDeleted { get; private set; }

    public IReadOnlyList<LeaveApplicationDay> Days => _days;

    /// <summary>The workflow trail, in the order the decisions were made.</summary>
    public IReadOnlyList<LeaveApproval> Approvals => _approvals;

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>The level whose decision it waits for; null once it is decided or cancelled.</summary>
    public LeaveApprovalLevel? AwaitingLevel => Status switch
    {
        LeaveApplicationStatus.Pending => LeaveApprovalLevel.Manager,
        LeaveApplicationStatus.ManagerApproved => LeaveApprovalLevel.Hr,
        _ => null,
    };

    /// <summary>Its days are reserved on a balance (BR-13), not yet taken.</summary>
    public bool HoldsReservation => Status is LeaveApplicationStatus.Pending or LeaveApplicationStatus.ManagerApproved;

    /// <summary>Submits an application for the employee. Its days are reserved by the caller (BR-13).</summary>
    /// <param name="appliedAtUtc">The server's clock (never the client's).</param>
    /// <exception cref="ArgumentException">The count is for no working day, the reason is blank or too long, or the time isn't UTC.</exception>
    public static LeaveApplication Submit(
        Employee employee,
        LeaveType leaveType,
        LeaveDayCount count,
        bool isHalfDayStart,
        bool isHalfDayEnd,
        string reason,
        string? attachmentPath,
        DateTime appliedAtUtc)
    {
        if (count.TotalDays <= 0)
        {
            throw new ArgumentException("An application takes at least one working day.", nameof(count));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Trim().Length > ReasonMaxLength)
        {
            throw new ArgumentException($"A reason is at most {ReasonMaxLength} characters.", nameof(reason));
        }

        RequireUtc(appliedAtUtc);

        var application = new LeaveApplication
        {
            Employee = employee,
            EmployeeId = employee.Id,
            LeaveType = leaveType,
            LeaveTypeId = leaveType.Id,
            FromDate = count.FromDate,
            ToDate = count.ToDate,
            TotalDays = count.TotalDays,
            IsHalfDayStart = isHalfDayStart,
            IsHalfDayEnd = isHalfDayEnd,
            Reason = reason.Trim(),
            AttachmentPath = attachmentPath,
            Status = LeaveApplicationStatus.Pending,
            RequiresHrApproval = leaveType.RequiresHrApproval,
            AppliedAtUtc = appliedAtUtc,
        };
        application._days.AddRange(count.Days.Select(d => new LeaveApplicationDay(application, d.Date, d.Portion)));
        application._domainEvents.Add(new LeaveApplicationSubmitted(application.PublicId));
        return application;
    }

    /// <summary>True when <paramref name="employeeId"/> applied, so they can't decide it (BR-09).</summary>
    public bool IsAppliedBy(long employeeId) => EmployeeId == employeeId;

    /// <summary>The application's days per calendar year, for the balances they are reserved or taken on.</summary>
    public IReadOnlyDictionary<int, decimal> DaysByYear() =>
        _days.GroupBy(d => d.LeaveDate.Year).ToDictionary(g => g.Key, g => g.Sum(d => LeaveDayCounter.Days(d.DayPortion)));

    /// <summary>
    /// Approves at the level the application waits for. Returns true when that was the final approval: the
    /// days are then taken (the caller moves them on the balance) and the dates are recalculated as OnLeave.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Not waiting for a decision, the approver applied (BR-09), or the approver already approved it at the manager level.
    /// </exception>
    public bool Approve(Employee approver, DateTime nowUtc, string? comment)
    {
        var level = Decide(approver, nowUtc, comment, LeaveApprovalDecision.Approved);
        var isFinal = level == LeaveApprovalLevel.Hr || !RequiresHrApproval;
        Status = isFinal ? LeaveApplicationStatus.Approved : LeaveApplicationStatus.ManagerApproved;
        _domainEvents.Add(new LeaveApplicationDecided(PublicId, Status));

        if (isFinal)
        {
            _domainEvents.Add(new AttendanceRecalculationRequested([EmployeeId], FromDate, ToDate, RecalculationReason.LeaveApproved));
        }

        return isFinal;
    }

    /// <summary>Rejects at the level the application waits for; the caller gives the reserved days back.</summary>
    /// <exception cref="ArgumentException">No comment: a rejection says why.</exception>
    /// <exception cref="InvalidOperationException">Not waiting for a decision, or the approver applied (BR-09).</exception>
    public void Reject(Employee approver, DateTime nowUtc, string comment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(comment);
        Decide(approver, nowUtc, comment, LeaveApprovalDecision.Rejected);
        Status = LeaveApplicationStatus.Rejected;
        ReleaseDays();
        _domainEvents.Add(new LeaveApplicationDecided(PublicId, Status));
    }

    /// <summary>
    /// Cancels a pending or approved application and returns the status it had, so the caller knows whether
    /// to give back reserved or taken days. Cancelling approved leave recalculates its dates (FR-6.7).
    /// </summary>
    /// <exception cref="InvalidOperationException">It is already rejected or cancelled.</exception>
    /// <exception cref="ArgumentException">The time isn't UTC, or the reason is too long.</exception>
    public LeaveApplicationStatus Cancel(DateTime nowUtc, string? reason)
    {
        if (!HoldsReservation && Status != LeaveApplicationStatus.Approved)
        {
            throw new InvalidOperationException($"The application is {Status}; only pending or approved leave can be cancelled.");
        }

        RequireUtc(nowUtc);
        if (reason?.Trim().Length > CommentMaxLength)
        {
            throw new ArgumentException($"A reason is at most {CommentMaxLength} characters.", nameof(reason));
        }

        var previous = Status;
        Status = LeaveApplicationStatus.Cancelled;
        CancelledAtUtc = nowUtc;
        CancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        ReleaseDays();

        if (previous == LeaveApplicationStatus.Approved)
        {
            _domainEvents.Add(new AttendanceRecalculationRequested([EmployeeId], FromDate, ToDate, RecalculationReason.LeaveCancelled));
        }

        return previous;
    }

    public void ClearDomainEvents() => _domainEvents.Clear();

    private LeaveApprovalLevel Decide(Employee approver, DateTime nowUtc, string? comment, LeaveApprovalDecision decision)
    {
        if (AwaitingLevel is not { } level)
        {
            throw new InvalidOperationException($"The application is {Status}, not waiting for a decision.");
        }

        if (IsAppliedBy(approver.Id))
        {
            throw new InvalidOperationException("An employee can't decide their own leave application (BR-09).");
        }

        if (level == LeaveApprovalLevel.Hr && _approvals.Any(a => a.ApproverId == approver.Id))
        {
            throw new InvalidOperationException("The HR approval must come from someone other than the manager who approved.");
        }

        RequireUtc(nowUtc);
        if (comment?.Trim().Length > CommentMaxLength)
        {
            throw new ArgumentException($"A comment is at most {CommentMaxLength} characters.", nameof(comment));
        }

        _approvals.Add(new LeaveApproval(this, level, approver, decision, comment, nowUtc));
        return level;
    }

    /// <summary>Frees the dates, so the employee may apply for them again (the days stay, as history).</summary>
    private void ReleaseDays()
    {
        foreach (var day in _days)
        {
            day.Release();
        }
    }

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The time must be UTC.", nameof(value));
        }
    }
}

/// <summary>
/// One working day a leave application takes (spec §3.2 LeaveApplicationDays), so attendance can join leave
/// by employee and date. Released (soft-deleted) when the application is rejected or cancelled; a live day
/// is unique per employee and date, which is what stops two applications from taking the same day.
/// </summary>
public sealed class LeaveApplicationDay : BaseEntity, ISoftDeletable
{
    // For EF Core.
    private LeaveApplicationDay()
    {
    }

    internal LeaveApplicationDay(LeaveApplication application, DateOnly leaveDate, LeaveDayPortion portion)
    {
        LeaveApplication = application;
        EmployeeId = application.EmployeeId;
        LeaveDate = leaveDate;
        DayPortion = portion;
    }

    public long LeaveApplicationId { get; private set; }

    public LeaveApplication LeaveApplication { get; private set; } = null!;

    /// <summary>The applicant, copied from the application so the unique index and attendance can use it directly.</summary>
    public long EmployeeId { get; private set; }

    public DateOnly LeaveDate { get; private set; }

    public LeaveDayPortion DayPortion { get; private set; }

    public bool IsDeleted { get; private set; }

    internal void Release() => IsDeleted = true;
}

/// <summary>One decision in an application's workflow trail (spec §3.2 LeaveApprovals). Never changed once saved.</summary>
public sealed class LeaveApproval : BaseEntity, IAppendOnly
{
    // For EF Core.
    private LeaveApproval()
    {
    }

    internal LeaveApproval(
        LeaveApplication application,
        LeaveApprovalLevel level,
        Employee approver,
        LeaveApprovalDecision decision,
        string? comment,
        DateTime actionedAtUtc)
    {
        LeaveApplication = application;
        ApprovalLevel = level;
        Approver = approver;
        ApproverId = approver.Id;
        Status = decision;
        Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        ActionedAtUtc = actionedAtUtc;
    }

    public long LeaveApplicationId { get; private set; }

    public LeaveApplication LeaveApplication { get; private set; } = null!;

    public LeaveApprovalLevel ApprovalLevel { get; private set; }

    /// <summary>The approver's employee record: BR-09 compares employees.</summary>
    public long ApproverId { get; private set; }

    public Employee Approver { get; private set; } = null!;

    public LeaveApprovalDecision Status { get; private set; }

    public string? Comment { get; private set; }

    public DateTime ActionedAtUtc { get; private set; }
}
