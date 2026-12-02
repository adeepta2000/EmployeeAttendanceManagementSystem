using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;

namespace Attendance.Domain.Overtime;

/// <summary>Persisted as TINYINT, so never renumber existing members. Zero is deliberately unused.</summary>
public enum OvertimeAuthorizationStatus : byte
{
    /// <summary>In force: in pre-approved mode the date's OT counts up to the authorized minutes.</summary>
    Authorized = 1,

    /// <summary>Withdrawn before the day; it no longer counts.</summary>
    Cancelled = 2,
}

/// <summary>
/// A manager's authorization of OT for one employee on one date, raised before the day (FR-5.5, spec §3.2). In a
/// department whose OT rule is in pre-approved mode, only the authorized minutes count, and none without one.
/// In auto-calculated mode it is kept but has no effect.
/// </summary>
/// <remarks>
/// <para>Raising it is the authorization: the manager who raises it is the authority, so there is no separate
/// approval step (the OT record that results still needs approval, FR-5.6). Nobody authorizes their own OT
/// (BR-09). It can be changed or cancelled until the day has passed, never afterwards.</para>
/// <para>Each change raises <see cref="AttendanceRecalculationRequested"/> for the date, which matters only when
/// the date is today (processing never runs ahead of today).</para>
/// </remarks>
public sealed class OvertimeAuthorization : BaseEntity, IHasPublicId, ISoftDeletable, IHasDomainEvents
{
    public const int ReasonMaxLength = 500;

    /// <summary>The most OT minutes one authorization may cover: a whole day.</summary>
    public const int MaxMinutes = 24 * 60;

    private readonly List<IDomainEvent> _domainEvents = [];

    // For EF Core and Raise.
    private OvertimeAuthorization()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    /// <summary>The date the OT is authorized for; for a night shift, the date it starts (BR-12).</summary>
    public DateOnly AuthorizationDate { get; private set; }

    public int AuthorizedMinutes { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    /// <summary>The manager who raised, and so authorized, it.</summary>
    public long RequestedById { get; private set; }

    public Employee RequestedBy { get; private set; } = null!;

    public DateTime RequestedAtUtc { get; private set; }

    public OvertimeAuthorizationStatus Status { get; private set; }

    public long? CancelledById { get; private set; }

    public Employee? CancelledBy { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    public bool IsDeleted { get; private set; }

    public bool IsAuthorized => Status == OvertimeAuthorizationStatus.Authorized;

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>The manager authorizes OT for the employee on the date.</summary>
    /// <param name="today">Today in Asia/Dhaka, from the server clock.</param>
    /// <exception cref="InvalidOperationException">The manager is the employee (BR-09), or the date has passed.</exception>
    /// <exception cref="ArgumentException">The minutes are out of range, the reason is blank or too long, or the time isn't UTC.</exception>
    public static OvertimeAuthorization Raise(
        Employee employee, Employee requestedBy, DateOnly date, int minutes, string reason, DateTime nowUtc, DateOnly today)
    {
        if (employee.Id == requestedBy.Id)
        {
            throw new InvalidOperationException("Nobody authorizes their own overtime (BR-09).");
        }

        EnsureNotPast(date, today);
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The time must be UTC.", nameof(nowUtc));
        }

        var authorization = new OvertimeAuthorization
        {
            Employee = employee,
            EmployeeId = employee.Id,
            RequestedBy = requestedBy,
            RequestedById = requestedBy.Id,
            RequestedAtUtc = nowUtc,
            AuthorizationDate = date,
            Status = OvertimeAuthorizationStatus.Authorized,
        };
        authorization.Apply(minutes, reason);
        authorization.RequestRecalculation();
        return authorization;
    }

    /// <summary>True when <paramref name="employeeId"/> is the employee the OT is for, so they may not change it (BR-09).</summary>
    public bool IsFor(long employeeId) => EmployeeId == employeeId;

    /// <summary>Changes the authorized minutes or the reason.</summary>
    /// <exception cref="InvalidOperationException">It is cancelled, or the date has passed.</exception>
    public void Update(int minutes, string reason, DateOnly today)
    {
        EnsureChangeable(today);
        var changed = minutes != AuthorizedMinutes;
        Apply(minutes, reason);
        if (changed)
        {
            RequestRecalculation();
        }
    }

    /// <summary>Withdraws the authorization before the day has passed.</summary>
    /// <exception cref="InvalidOperationException">It is already cancelled, or the date has passed.</exception>
    public void Cancel(Employee cancelledBy, DateTime nowUtc, DateOnly today)
    {
        EnsureChangeable(today);
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The time must be UTC.", nameof(nowUtc));
        }

        Status = OvertimeAuthorizationStatus.Cancelled;
        CancelledBy = cancelledBy;
        CancelledById = cancelledBy.Id;
        CancelledAtUtc = nowUtc;
        RequestRecalculation();
    }

    public void ClearDomainEvents() => _domainEvents.Clear();

    private void EnsureChangeable(DateOnly today)
    {
        if (!IsAuthorized)
        {
            throw new InvalidOperationException($"The authorization is {Status}.");
        }

        EnsureNotPast(AuthorizationDate, today);
    }

    private static void EnsureNotPast(DateOnly date, DateOnly today)
    {
        if (date < today)
        {
            throw new InvalidOperationException("Overtime is authorized before the day, never afterwards (FR-5.5).");
        }
    }

    private void Apply(int minutes, string reason)
    {
        if (minutes is < 1 or > MaxMinutes)
        {
            throw new ArgumentOutOfRangeException(nameof(minutes), $"Authorized minutes must be from 1 to {MaxMinutes}.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Trim().Length > ReasonMaxLength)
        {
            throw new ArgumentException($"A reason is at most {ReasonMaxLength} characters.", nameof(reason));
        }

        AuthorizedMinutes = minutes;
        Reason = reason.Trim();
    }

    private void RequestRecalculation() =>
        _domainEvents.Add(new AttendanceRecalculationRequested(
            [EmployeeId], AuthorizationDate, AuthorizationDate, RecalculationReason.OvertimeAuthorizationChanged));
}
