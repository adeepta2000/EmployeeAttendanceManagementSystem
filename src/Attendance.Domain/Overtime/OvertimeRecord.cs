using Attendance.Domain.Common;
using Attendance.Domain.Notifications;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Overtime;

/// <summary>
/// The manager's decision on an OT record (FR-5.6). Persisted as TINYINT, so never renumber existing members.
/// </summary>
/// <remarks>
/// Spec §3.2 also lists <c>ExceedsCap</c> as a status. Here it is a pair of flags instead
/// (<see cref="OvertimeRecord.ExceedsDailyCap"/>, <see cref="OvertimeRecord.ExceedsMonthlyCap"/>): a record can
/// exceed a cap and wait for its manager at the same time, and HR's override must not be undone by, or undo,
/// the manager's decision.
/// </remarks>
public enum OvertimeRecordStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>What processing calculated about one employee-date's OT, for its <see cref="OvertimeRecord"/>.</summary>
/// <param name="RuleId">Internal ID of the rule it was calculated with.</param>
/// <param name="PunchedOtMinutes">The OT the punches show after threshold and rounding.</param>
/// <param name="AuthorizedMinutes">The pre-approved limit applied (FR-5.5); null in auto-calculated mode.</param>
/// <param name="RawOtMinutes">The OT that counts, in full even above a cap (BR-07).</param>
public sealed record OvertimeOutcome(
    long RuleId,
    DayType DayType,
    int PunchedOtMinutes,
    int? AuthorizedMinutes,
    int RawOtMinutes,
    decimal Multiplier,
    bool ExceedsDailyCap)
{
    /// <summary>The OT of a processed day: null when it has none to record (no rule, a day still open, or nothing that counts).</summary>
    public static OvertimeOutcome? From(AttendanceResult result, OvertimeRule? rule, int? authorizedMinutes) =>
        rule is null || result.Status == AttendanceStatus.Pending || result.OtMinutes <= 0
            ? null
            : new OvertimeOutcome(
                rule.Id,
                result.DayType,
                result.PunchedOtMinutes,
                rule.RequiresPreApproval ? authorizedMinutes ?? 0 : null,
                result.OtMinutes,
                rule.Multiplier,
                result.OtExceedsDailyCap);

    /// <summary>Raw × multiplier, rounded to a whole minute (a half rounds up), as spec §3.2 defines EquivalentMinutes.</summary>
    public int EquivalentMinutes => (int)Math.Round(RawOtMinutes * Multiplier, MidpointRounding.AwayFromZero);
}

/// <summary>
/// The OT of one employee on one date (spec §3.2), written by attendance processing next to its
/// <see cref="AttendanceDaily"/> row and decided by the employee's manager (FR-5.6). One row per employee and
/// date, live or removed, so processing is idempotent.
/// </summary>
/// <remarks>
/// <para>BR-07 and FR-5.4: OT above the daily cap, or past the monthly cap, is recorded in full and flagged;
/// it never enters the payroll export (<see cref="IsPayrollReady"/>) until HR overrides the flag with a reason.</para>
/// <para>When reprocessing changes what counts (minutes, multiplier, day type or rule), the earlier decision and
/// any override no longer fit: the record goes back to Pending, and an override is cleared. A change in the cap
/// flags alone keeps the decision but clears the override.</para>
/// </remarks>
public sealed class OvertimeRecord : BaseEntity, IHasPublicId, ISoftDeletable, IHasDomainEvents
{
    public const int CommentMaxLength = 500;
    public const int OverrideReasonMaxLength = 500;

    private readonly List<IDomainEvent> _domainEvents = [];

    // For EF Core and Create.
    private OvertimeRecord()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    /// <summary>For a night shift, the date it started (BR-12).</summary>
    public DateOnly AttendanceDate { get; private set; }

    public long AttendanceDailyId { get; private set; }

    public AttendanceDaily AttendanceDaily { get; private set; } = null!;

    public DayType DayType { get; private set; }

    /// <summary>What the punches show after threshold and rounding, before any pre-approval limit.</summary>
    public int PunchedOtMinutes { get; private set; }

    /// <summary>The authorized minutes applied in pre-approved mode (0 without an authorization); null in auto-calculated mode.</summary>
    public int? AuthorizedMinutes { get; private set; }

    /// <summary>The OT that counts, recorded in full even above a cap (BR-07).</summary>
    public int RawOtMinutes { get; private set; }

    /// <summary>The minutes the manager approved; null until approved.</summary>
    public int? ApprovedOtMinutes { get; private set; }

    public decimal AppliedMultiplier { get; private set; }

    /// <summary><see cref="RawOtMinutes"/> × <see cref="AppliedMultiplier"/>, persisted.</summary>
    public int EquivalentMinutes { get; private set; }

    /// <summary>The rule the record was first calculated with, kept while the date's day type stays the same.</summary>
    public long OvertimeRuleId { get; private set; }

    public OvertimeRule OvertimeRule { get; private set; } = null!;

    public OvertimeRecordStatus Status { get; private set; }

    /// <summary>The employee who approved or rejected it.</summary>
    public long? ApproverId { get; private set; }

    public Employee? Approver { get; private set; }

    /// <summary>When it was approved or rejected (the spec's name covers both decisions).</summary>
    public DateTime? ApprovedAtUtc { get; private set; }

    public string? ApproverComment { get; private set; }

    public bool ExceedsDailyCap { get; private set; }

    public bool ExceedsMonthlyCap { get; private set; }

    /// <summary>The HR employee who released a cap-exceeding record for payroll.</summary>
    public long? CapOverriddenById { get; private set; }

    public Employee? CapOverriddenBy { get; private set; }

    public DateTime? CapOverriddenAtUtc { get; private set; }

    public string? OverrideReason { get; private set; }

    /// <summary>Set when the date no longer has OT, e.g. after a regularization; restored if it has some again.</summary>
    public bool IsDeleted { get; private set; }

    public bool ExceedsCap => ExceedsDailyCap || ExceedsMonthlyCap;

    /// <summary><see cref="OvertimeAwaitingApproval"/> when the record becomes pending (FR-11.2).</summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    public bool IsCapOverridden => CapOverriddenAtUtc is not null;

    /// <summary>
    /// The record may enter the payroll export: live, approved by the manager (FR-5.6), and within the caps or
    /// released by HR (BR-07).
    /// </summary>
    public bool IsPayrollReady => !IsDeleted && Status == OvertimeRecordStatus.Approved && (!ExceedsCap || IsCapOverridden);

    /// <summary>Whether the record counts towards the monthly cap: live and not rejected.</summary>
    public bool CountsTowardsMonthlyCap => !IsDeleted && Status != OvertimeRecordStatus.Rejected;

    /// <summary>A new, pending record for the processed day.</summary>
    public static OvertimeRecord Create(AttendanceDaily daily, OvertimeOutcome outcome)
    {
        var record = new OvertimeRecord
        {
            // A new daily row has no ID yet; EF sets the key from the navigation when both are saved.
            AttendanceDaily = daily,
            AttendanceDailyId = daily.Id,
            EmployeeId = daily.EmployeeId,
            AttendanceDate = daily.AttendanceDate,
            Status = OvertimeRecordStatus.Pending,
        };
        record.Write(outcome);
        record._domainEvents.Add(new OvertimeAwaitingApproval(record.PublicId));
        return record;
    }

    /// <summary>
    /// Stores a new calculation of the same date, or restores a removed record with it. Returns false, changing
    /// nothing, when the record is live and already holds exactly these values.
    /// </summary>
    public bool Apply(OvertimeOutcome outcome)
    {
        if (!IsDeleted && Matches(outcome))
        {
            return false;
        }

        var countsChanged = IsDeleted
            || OvertimeRuleId != outcome.RuleId
            || DayType != outcome.DayType
            || RawOtMinutes != outcome.RawOtMinutes
            || AppliedMultiplier != outcome.Multiplier;
        var flagChanged = ExceedsDailyCap != outcome.ExceedsDailyCap;

        // The manager was already told about a live pending record; a restored or reset one is news again.
        var wasAwaiting = !IsDeleted && Status == OvertimeRecordStatus.Pending;

        Write(outcome);
        IsDeleted = false;

        if (countsChanged)
        {
            ResetDecision();
            if (!wasAwaiting)
            {
                _domainEvents.Add(new OvertimeAwaitingApproval(PublicId));
            }
        }

        if (countsChanged || flagChanged)
        {
            ClearOverride();
        }

        return true;
    }

    /// <summary>Sets the monthly-cap flag; a change clears any HR override. Returns whether it changed.</summary>
    public bool SetExceedsMonthlyCap(bool exceeds)
    {
        if (ExceedsMonthlyCap == exceeds)
        {
            return false;
        }

        ExceedsMonthlyCap = exceeds;
        ClearOverride();
        return true;
    }

    /// <summary>Removes (soft-deletes) the record when its date no longer has OT; false if it was already removed.</summary>
    public bool Remove()
    {
        if (IsDeleted)
        {
            return false;
        }

        IsDeleted = true;
        return true;
    }

    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>True when <paramref name="employeeId"/> is the record's employee, so they can't decide it (BR-09).</summary>
    public bool IsFor(long employeeId) => EmployeeId == employeeId;

    /// <summary>The manager approves the OT that counts (FR-5.6). A flagged record still needs HR's override for payroll.</summary>
    /// <exception cref="InvalidOperationException">Not pending, removed, or the approver is the employee (BR-09).</exception>
    public void Approve(Employee approver, DateTime nowUtc, string? comment)
    {
        Decide(approver, nowUtc, comment, OvertimeRecordStatus.Approved);
        ApprovedOtMinutes = RawOtMinutes;
    }

    /// <exception cref="InvalidOperationException">Not pending, removed, or the approver is the employee (BR-09).</exception>
    /// <exception cref="ArgumentException">No comment: a rejection says why.</exception>
    public void Reject(Employee approver, DateTime nowUtc, string comment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(comment);
        Decide(approver, nowUtc, comment, OvertimeRecordStatus.Rejected);
        ApprovedOtMinutes = null;
    }

    /// <summary>HR releases a cap-exceeding record for payroll, saying why (BR-07). It is never truncated.</summary>
    /// <exception cref="InvalidOperationException">
    /// It exceeds no cap, is already released, is rejected or removed, or HR is overriding their own OT (BR-09).
    /// </exception>
    /// <exception cref="ArgumentException">No reason, or one that is too long.</exception>
    public void OverrideCap(Employee hr, DateTime nowUtc, string reason)
    {
        if (IsFor(hr.Id))
        {
            throw new InvalidOperationException("Nobody releases their own overtime (BR-09).");
        }

        if (IsDeleted || Status == OvertimeRecordStatus.Rejected || !ExceedsCap || IsCapOverridden)
        {
            throw new InvalidOperationException("Only a live, unreleased record above a cap can be released.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Trim().Length > OverrideReasonMaxLength)
        {
            throw new ArgumentException($"A reason is at most {OverrideReasonMaxLength} characters.", nameof(reason));
        }

        EnsureUtc(nowUtc);
        CapOverriddenBy = hr;
        CapOverriddenById = hr.Id;
        CapOverriddenAtUtc = nowUtc;
        OverrideReason = reason.Trim();
    }

    private bool Matches(OvertimeOutcome outcome) =>
        OvertimeRuleId == outcome.RuleId
        && DayType == outcome.DayType
        && PunchedOtMinutes == outcome.PunchedOtMinutes
        && AuthorizedMinutes == outcome.AuthorizedMinutes
        && RawOtMinutes == outcome.RawOtMinutes
        && AppliedMultiplier == outcome.Multiplier
        && EquivalentMinutes == outcome.EquivalentMinutes
        && ExceedsDailyCap == outcome.ExceedsDailyCap;

    private void Write(OvertimeOutcome outcome)
    {
        if (outcome.RawOtMinutes <= 0 || outcome.PunchedOtMinutes < outcome.RawOtMinutes)
        {
            throw new ArgumentException("An OT record needs minutes that count, and never more than the punches show (BR-05).", nameof(outcome));
        }

        OvertimeRuleId = outcome.RuleId;
        DayType = outcome.DayType;
        PunchedOtMinutes = outcome.PunchedOtMinutes;
        AuthorizedMinutes = outcome.AuthorizedMinutes;
        RawOtMinutes = outcome.RawOtMinutes;
        AppliedMultiplier = outcome.Multiplier;
        EquivalentMinutes = outcome.EquivalentMinutes;
        ExceedsDailyCap = outcome.ExceedsDailyCap;
    }

    private void Decide(Employee approver, DateTime nowUtc, string? comment, OvertimeRecordStatus decision)
    {
        if (IsFor(approver.Id))
        {
            throw new InvalidOperationException("An employee can't decide their own overtime (BR-09).");
        }

        if (IsDeleted || Status != OvertimeRecordStatus.Pending)
        {
            throw new InvalidOperationException($"The record is {(IsDeleted ? "removed" : Status.ToString())}, not pending.");
        }

        if (comment?.Trim().Length > CommentMaxLength)
        {
            throw new ArgumentException($"A comment is at most {CommentMaxLength} characters.", nameof(comment));
        }

        EnsureUtc(nowUtc);
        Status = decision;
        Approver = approver;
        ApproverId = approver.Id;
        ApprovedAtUtc = nowUtc;
        ApproverComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }

    private void ResetDecision()
    {
        Status = OvertimeRecordStatus.Pending;
        Approver = null;
        ApproverId = null;
        ApprovedAtUtc = null;
        ApproverComment = null;
        ApprovedOtMinutes = null;
    }

    private void ClearOverride()
    {
        CapOverriddenBy = null;
        CapOverriddenById = null;
        CapOverriddenAtUtc = null;
        OverrideReason = null;
    }

    private static void EnsureUtc(DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The time must be UTC.", nameof(nowUtc));
        }
    }
}

/// <summary>
/// The monthly OT cap (FR-5.4): an employee's OT is added up through each calendar month in date order, and
/// every day on which the running total passes that day's rule's monthly cap is flagged. Like the daily cap
/// (BR-07) nothing is truncated; the flag holds the day back from payroll until HR overrides it.
/// </summary>
/// <remarks>Rejected and removed records don't count: that OT isn't being paid.</remarks>
public static class OvertimeMonthlyCap
{
    /// <summary>One day of OT in a month: its date, the minutes that count, and its rule's monthly cap (null: none).</summary>
    public sealed record Day(DateOnly Date, int Minutes, int? MonthlyCapMinutes);

    /// <summary>The dates whose running monthly total passes their cap. Days of different months are totalled separately.</summary>
    public static IReadOnlySet<DateOnly> FindExceeding(IEnumerable<Day> days)
    {
        var exceeding = new HashSet<DateOnly>();
        foreach (var month in days.GroupBy(d => (d.Date.Year, d.Date.Month)))
        {
            var total = 0;
            foreach (var day in month.OrderBy(d => d.Date))
            {
                total += day.Minutes;
                if (day.MonthlyCapMinutes is { } cap && total > cap)
                {
                    exceeding.Add(day.Date);
                }
            }
        }

        return exceeding;
    }

    /// <summary>
    /// Sets <see cref="OvertimeRecord.ExceedsMonthlyCap"/> on the records, which must be every record of each
    /// employee-month they cover. Returns how many changed.
    /// </summary>
    /// <param name="monthlyCapOf">The monthly cap of a rule, by its internal ID.</param>
    public static int Apply(IEnumerable<OvertimeRecord> records, Func<long, int?> monthlyCapOf)
    {
        var changed = 0;
        foreach (var employee in records.GroupBy(r => r.EmployeeId))
        {
            var counting = employee.Where(r => r.CountsTowardsMonthlyCap).ToList();
            var exceeding = FindExceeding(counting.Select(r => new Day(r.AttendanceDate, r.RawOtMinutes, monthlyCapOf(r.OvertimeRuleId))));
            foreach (var record in employee)
            {
                changed += record.SetExceedsMonthlyCap(record.CountsTowardsMonthlyCap && exceeding.Contains(record.AttendanceDate)) ? 1 : 0;
            }
        }

        return changed;
    }
}
