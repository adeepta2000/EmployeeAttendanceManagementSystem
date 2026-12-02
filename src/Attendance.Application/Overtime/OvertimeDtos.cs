using Attendance.Application.Organization;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;

namespace Attendance.Application.Overtime;

/// <summary>An OT rule (FR-5.1 to FR-5.5).</summary>
/// <param name="Department">Null for the company-wide default.</param>
/// <param name="RoundingMinutes">The rounding step; 0 for none.</param>
/// <param name="DailyCapMinutes">Null for no daily cap.</param>
/// <param name="MonthlyCapMinutes">Null for no monthly cap.</param>
/// <param name="RequiresPreApproval">Pre-approved mode (FR-5.5); otherwise auto-calculated from punches.</param>
/// <param name="EffectiveTo">The last date it applies; null while open-ended.</param>
public sealed record OvertimeRuleDto(
    Guid PublicId,
    string Name,
    OrgUnitRef? Department,
    DayType DayType,
    decimal Multiplier,
    int MinimumMinutes,
    int RoundingMinutes,
    OvertimeRoundingMode RoundingMode,
    int? DailyCapMinutes,
    int? MonthlyCapMinutes,
    bool RequiresPreApproval,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive);

/// <summary>An OT rule as referenced from a record.</summary>
public sealed record OvertimeRuleRef(Guid PublicId, string Name);

/// <summary>The rule that applies to a department's day type on a date.</summary>
/// <param name="Rule">The department's own rule, else the company default; null when neither exists (no OT).</param>
/// <param name="IsCompanyDefault">The rule is the company-wide fallback, not the department's own.</param>
public sealed record EffectiveOvertimeRuleDto(DayType DayType, OvertimeRuleDto? Rule, bool IsCompanyDefault);

/// <summary>A manager's authorization of OT before the day (FR-5.5).</summary>
/// <param name="RequestedBy">The manager who raised, and so authorized, it.</param>
public sealed record OvertimeAuthorizationDto(
    Guid PublicId,
    EmployeeRef Employee,
    DateOnly AuthorizationDate,
    int AuthorizedMinutes,
    string Reason,
    EmployeeRef RequestedBy,
    DateTime RequestedAtUtc,
    OvertimeAuthorizationStatus Status,
    EmployeeRef? CancelledBy,
    DateTime? CancelledAtUtc);

/// <summary>One employee-date of OT (spec §3.2) and where it stands.</summary>
/// <param name="PunchedOtMinutes">What the punches show after threshold and rounding.</param>
/// <param name="AuthorizedMinutes">The pre-approved limit applied (0 without an authorization); null in auto-calculated mode.</param>
/// <param name="RawOtMinutes">The OT that counts, in full even above a cap (BR-07).</param>
/// <param name="ApprovedOtMinutes">Set once the manager approves.</param>
/// <param name="EquivalentMinutes">RawOtMinutes × AppliedMultiplier.</param>
/// <param name="OvertimeRule">The rule it was calculated with.</param>
/// <param name="ExceedsDailyCap">Above the rule's daily cap: held back from payroll until HR overrides it.</param>
/// <param name="ExceedsMonthlyCap">Past the rule's monthly cap that month: held back likewise.</param>
/// <param name="IsPayrollReady">Approved, and within the caps or released by HR: it may enter the payroll export.</param>
public sealed record OvertimeRecordDto(
    Guid PublicId,
    EmployeeRef Employee,
    DateOnly AttendanceDate,
    DayType DayType,
    int PunchedOtMinutes,
    int? AuthorizedMinutes,
    int RawOtMinutes,
    int? ApprovedOtMinutes,
    decimal AppliedMultiplier,
    int EquivalentMinutes,
    OvertimeRuleRef OvertimeRule,
    OvertimeRecordStatus Status,
    EmployeeRef? Approver,
    DateTime? ApprovedAtUtc,
    string? ApproverComment,
    bool ExceedsDailyCap,
    bool ExceedsMonthlyCap,
    EmployeeRef? CapOverriddenBy,
    DateTime? CapOverriddenAtUtc,
    string? OverrideReason,
    bool IsPayrollReady);
