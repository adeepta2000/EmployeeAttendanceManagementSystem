using Attendance.Domain.Organization;
using Attendance.Domain.Overtime;
using Attendance.Shared.Results;

namespace Attendance.Application.Overtime;

public static class OvertimeRuleErrors
{
    public static readonly Error NotFound = new("overtime_rule.not_found", "The overtime rule was not found.", ErrorType.NotFound);

    public static readonly Error DepartmentNotFound = new(
        "overtime_rule.department_not_found", "The department was not found, or is retired.", ErrorType.Validation);

    public static Error Invalid(string message) => new("overtime_rule.invalid", message, ErrorType.Validation);

    /// <summary>Two active rules for the same department and day type would apply on the same date.</summary>
    public static Error Overlap(OvertimeRule other) => new(
        "overtime_rule.overlap",
        $"'{other.Name}' already applies from {other.EffectiveFrom:yyyy-MM-dd}{(other.EffectiveTo is { } to ? $" to {to:yyyy-MM-dd}" : " onwards")} to the same department and day type. End it first, or choose dates outside it.",
        ErrorType.Conflict);

    /// <summary>The change would rewrite the terms OT records were already calculated with.</summary>
    public static Error InUse(DateOnly first, DateOnly last) => new(
        "overtime_rule.in_use",
        $"Overtime from {first:yyyy-MM-dd} to {last:yyyy-MM-dd} was calculated with this rule, so only its name and end date can change. To change the terms, add a new rule from the date the change starts.",
        ErrorType.Conflict);

    /// <summary>The rule would no longer cover a date whose OT was calculated with it.</summary>
    public static Error History(OvertimeRule rule, DateOnly last) => new(
        "overtime_rule.history",
        $"Overtime for {last:yyyy-MM-dd} was already calculated with '{rule.Name}', so it must apply until at least that date. A replacing rule can start on {last.AddDays(1):yyyy-MM-dd} at the earliest.",
        ErrorType.Conflict);
}

public static class OvertimeAuthorizationErrors
{
    /// <summary>Also returned for an authorization of an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error NotFound = new(
        "overtime_authorization.not_found", "The overtime authorization was not found.", ErrorType.NotFound);

    /// <summary>Also returned for an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error EmployeeNotFound = new(
        "overtime_authorization.employee_not_found", "The employee was not found, or isn't active.", ErrorType.Validation);

    public static readonly Error NoEmployeeRecord = new(
        "overtime_authorization.no_employee_record", "Your account isn't linked to an active employee record.", ErrorType.Forbidden);

    /// <summary>BR-09: nobody authorizes, changes or cancels their own OT.</summary>
    public static readonly Error SelfAuthorization = new(
        "overtime_authorization.self_authorization", "You can't authorize your own overtime.", ErrorType.Forbidden);

    public static readonly Error PastDate = new(
        "overtime_authorization.past_date", "Overtime is authorized before the day, never afterwards (FR-5.5).", ErrorType.Validation);

    public static readonly Error BeforeJoining = new(
        "overtime_authorization.before_joining", "The employee hadn't joined yet on that date.", ErrorType.Validation);

    public static Error BeforeJoiningFor(Employee employee) => new(
        BeforeJoining.Code, $"{employee.FullName} hadn't joined yet on that date.", ErrorType.Validation);

    /// <summary>The bulk form of <see cref="Exists"/>: names who already has an authorization.</summary>
    public static Error ExistsFor(DateOnly date, IReadOnlyCollection<Employee> employees) => new(
        "overtime_authorization.exists",
        employees.Count == 1
            ? $"Overtime is already authorized for {employees.First().FullName} on {date:yyyy-MM-dd}. Change that authorization instead, or leave them out."
            : $"Overtime is already authorized on {date:yyyy-MM-dd} for {string.Join(", ", employees.Select(e => e.FullName))}. Change those authorizations instead, or leave them out.",
        ErrorType.Conflict);

    public static Error Exists(DateOnly date) => new(
        "overtime_authorization.exists",
        $"Overtime is already authorized for {date:yyyy-MM-dd}. Change that authorization instead.",
        ErrorType.Conflict);

    public static Error NotChangeable(OvertimeAuthorization authorization) => new(
        "overtime_authorization.not_changeable",
        authorization.IsAuthorized
            ? $"{authorization.AuthorizationDate:yyyy-MM-dd} has passed, so its authorization can no longer change."
            : "The authorization is already cancelled.",
        ErrorType.Conflict);
}

public static class OvertimeRecordErrors
{
    /// <summary>Also returned for a record of an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error NotFound = new("overtime.not_found", "The overtime record was not found.", ErrorType.NotFound);

    public static readonly Error NoEmployeeRecord = new(
        "overtime.no_employee_record", "Your account isn't linked to an active employee record.", ErrorType.Forbidden);

    /// <summary>BR-09: nobody decides or releases their own OT, whatever roles or scope they hold.</summary>
    public static readonly Error SelfApproval = new(
        "overtime.self_approval", "You can't approve, reject or release your own overtime.", ErrorType.Forbidden);

    public static readonly Error CapNotExceeded = new(
        "overtime.cap_not_exceeded", "This overtime is within its caps, so there is nothing to override.", ErrorType.Conflict);

    public static readonly Error AlreadyOverridden = new(
        "overtime.already_overridden", "This overtime was already released for payroll.", ErrorType.Conflict);

    public static readonly Error Rejected = new(
        "overtime.rejected", "This overtime was rejected, so it can't be released for payroll.", ErrorType.Conflict);

    public static Error NotPending(OvertimeRecordStatus status) => new(
        "overtime.not_pending", $"The overtime is already {status.ToString().ToLowerInvariant()}.", ErrorType.Conflict);

    public static Error PeriodLocked(DateOnly date) => new(
        "overtime.period_locked",
        $"{date:MMMM yyyy} is locked for attendance, so its overtime can't change (FR-10.1). Ask HR.",
        ErrorType.Conflict);
}
