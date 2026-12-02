using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using Attendance.Domain.Scheduling;

namespace Attendance.Domain.Overtime;

/// <summary>
/// An OT rule for one day type, for one department or (without one) the whole company, in force from
/// <see cref="EffectiveFrom"/> to <see cref="EffectiveTo"/> (spec §3.2, FR-5.1 to FR-5.5). The values are
/// configuration, never code.
/// </summary>
/// <remarks>
/// <para>Rules are effective-dated and never rewritten: an <see cref="OvertimeRecord"/> keeps the rule it was
/// calculated with. Once a record uses a rule, its terms, department, day type and start date are fixed; only
/// its name and end date may change, and never so that a record falls outside it. To change a rule from a date,
/// add a new rule from that date: the open-ended rule it replaces is ended the day before.</para>
/// <para>Retiring a rule (<see cref="IsActive"/> = false) stops it applying to dates processed afterwards; the
/// records that already use it keep it.</para>
/// </remarks>
public sealed class OvertimeRule : BaseEntity, IHasPublicId
{
    public const int NameMaxLength = 100;

    /// <summary>The largest multiplier a DECIMAL(4,2) holds.</summary>
    public const decimal MaxMultiplier = 99.99m;

    public const int MaxMinimumMinutes = 720;
    public const int MaxRoundingMinutes = 240;
    public const int MaxDailyCapMinutes = 24 * 60;
    public const int MaxMonthlyCapMinutes = 31 * 24 * 60;

    // For EF Core and Create.
    private OvertimeRule()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public string Name { get; private set; } = string.Empty;

    /// <summary>The department the rule is for; null for the company-wide default.</summary>
    public long? DepartmentId { get; private set; }

    public Department? Department { get; private set; }

    public DayType DayType { get; private set; }

    public decimal Multiplier { get; private set; }

    public int MinimumMinutes { get; private set; }

    public int RoundingMinutes { get; private set; }

    public OvertimeRoundingMode RoundingMode { get; private set; }

    public int? DailyCapMinutes { get; private set; }

    public int? MonthlyCapMinutes { get; private set; }

    /// <summary>The pre-approved mode of FR-5.5; otherwise OT is auto-calculated from punches.</summary>
    public bool RequiresPreApproval { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>The last date the rule applies; null while it is open-ended.</summary>
    public DateOnly? EffectiveTo { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <exception cref="ArgumentException">The name, terms or dates break <see cref="FindProblem"/>.</exception>
    public static OvertimeRule Create(
        string name, long? departmentId, DayType dayType, OvertimeTerms terms, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        var rule = new OvertimeRule();
        rule.Define(name, departmentId, dayType, terms, effectiveFrom, effectiveTo);
        return rule;
    }

    /// <summary>
    /// Why the values can't make a rule, or null when they can. The request validators check the same limits,
    /// with field-level messages.
    /// </summary>
    public static string? FindProblem(DayType dayType, OvertimeTerms terms, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        if (!Enum.IsDefined(dayType))
        {
            return "Unknown day type.";
        }

        if (terms.Multiplier <= 0 || terms.Multiplier > MaxMultiplier || terms.Multiplier != decimal.Round(terms.Multiplier, 2))
        {
            return $"The multiplier must be above 0 and at most {MaxMultiplier}, to two decimals.";
        }

        if (terms.MinimumMinutes is < 0 or > MaxMinimumMinutes)
        {
            return $"The minimum must be from 0 to {MaxMinimumMinutes} minutes.";
        }

        if (terms.RoundingMinutes is < 0 or > MaxRoundingMinutes || !Enum.IsDefined(terms.RoundingMode))
        {
            return $"Rounding must be from 0 to {MaxRoundingMinutes} minutes, Down or Nearest.";
        }

        if (terms.DailyCapMinutes is < 1 or > MaxDailyCapMinutes)
        {
            return $"The daily cap must be from 1 to {MaxDailyCapMinutes} minutes, or none.";
        }

        if (terms.MonthlyCapMinutes is < 1 or > MaxMonthlyCapMinutes)
        {
            return $"The monthly cap must be from 1 to {MaxMonthlyCapMinutes} minutes, or none.";
        }

        return effectiveTo < effectiveFrom ? "The rule can't end before it starts." : null;
    }

    public OvertimeTerms ToTerms() =>
        new(Multiplier, MinimumMinutes, RoundingMinutes, RoundingMode, DailyCapMinutes, MonthlyCapMinutes, RequiresPreApproval);

    /// <summary>The rule applies on the date: it is in its effective range (active or not).</summary>
    public bool Covers(DateOnly date) => date >= EffectiveFrom && (EffectiveTo is not { } to || date <= to);

    /// <summary>The rule's effective range shares a date with <paramref name="from"/>…<paramref name="to"/> (null: open-ended).</summary>
    public bool Overlaps(DateOnly from, DateOnly? to) =>
        (to is not { } end || EffectiveFrom <= end) && (EffectiveTo is not { } ownEnd || from <= ownEnd);

    /// <summary>Whether a rule for this department and day type competes with this one for the same dates.</summary>
    public bool SharesScopeWith(long? departmentId, DayType dayType) => DepartmentId == departmentId && DayType == dayType;

    /// <summary>
    /// True when the values differ only in name and end date from the rule's: the change a rule already used by
    /// OT records may take.
    /// </summary>
    public bool KeepsHistory(long? departmentId, DayType dayType, OvertimeTerms terms, DateOnly effectiveFrom) =>
        DepartmentId == departmentId && DayType == dayType && ToTerms() == Normalize(terms) && EffectiveFrom == effectiveFrom;

    /// <summary>Replaces everything about the rule. Only for a rule no OT record uses yet.</summary>
    /// <exception cref="ArgumentException">The values break <see cref="FindProblem"/>.</exception>
    public void Redefine(
        string name, long? departmentId, DayType dayType, OvertimeTerms terms, DateOnly effectiveFrom, DateOnly? effectiveTo) =>
        Define(name, departmentId, dayType, terms, effectiveFrom, effectiveTo);

    /// <exception cref="ArgumentException">The name is blank or too long.</exception>
    public void Rename(string name) => Name = CheckName(name);

    /// <summary>Ends the rule on <paramref name="effectiveTo"/>, or makes it open-ended again with null.</summary>
    /// <exception cref="ArgumentException">The end is before the start.</exception>
    public void EndOn(DateOnly? effectiveTo)
    {
        if (effectiveTo < EffectiveFrom)
        {
            throw new ArgumentException("The rule can't end before it starts.", nameof(effectiveTo));
        }

        EffectiveTo = effectiveTo;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;

    private void Define(
        string name, long? departmentId, DayType dayType, OvertimeTerms terms, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        terms = Normalize(terms);
        if (FindProblem(dayType, terms, effectiveFrom, effectiveTo) is { } problem)
        {
            throw new ArgumentException(problem);
        }

        Name = CheckName(name);
        DepartmentId = departmentId;
        DayType = dayType;
        Multiplier = terms.Multiplier;
        MinimumMinutes = terms.MinimumMinutes;
        RoundingMinutes = terms.RoundingMinutes;
        RoundingMode = terms.RoundingMode;
        DailyCapMinutes = terms.DailyCapMinutes;
        MonthlyCapMinutes = terms.MonthlyCapMinutes;
        RequiresPreApproval = terms.RequiresPreApproval;
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
    }

    /// <summary>A rounding step of 0 or 1 both mean "no rounding"; stored as 0.</summary>
    private static OvertimeTerms Normalize(OvertimeTerms terms) =>
        terms.RoundingMinutes == 1 ? terms with { RoundingMinutes = 0 } : terms;

    private static string CheckName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        return trimmed.Length <= NameMaxLength
            ? trimmed
            : throw new ArgumentException($"A name is at most {NameMaxLength} characters.", nameof(name));
    }
}

/// <summary>
/// Every OT rule, for finding the one that applies to an employee-date (FR-5.1, FR-5.5). Pure: built from the
/// rules once per processing run, then asked per day without touching the database.
/// </summary>
public sealed class OvertimeRuleBook
{
    private readonly IReadOnlyList<OvertimeRule> _rules;
    private readonly Dictionary<long, OvertimeRule> _byId;

    public OvertimeRuleBook(IEnumerable<OvertimeRule> rules)
    {
        _rules = [.. rules];
        _byId = _rules.Where(r => r.Id != 0).ToDictionary(r => r.Id);
    }

    /// <summary>
    /// The active rule of the department for the day type in force on the date; failing that, the active
    /// company-wide default; null when neither exists, and then no OT is calculated. Should two active rules
    /// overlap (the handlers prevent it), the one that started later wins.
    /// </summary>
    public OvertimeRule? Find(DayType dayType, long departmentId, DateOnly date) =>
        Latest(departmentId, dayType, date) ?? Latest(null, dayType, date);

    /// <summary>
    /// The rule an existing record keeps (any state, active or not) when it is still for the day's type; otherwise
    /// the rule <see cref="Find"/> gives. So a date's OT keeps the rule that applied when it was first calculated,
    /// whatever rules were added since.
    /// </summary>
    public OvertimeRule? Resolve(long? pinnedRuleId, DayType dayType, long departmentId, DateOnly date) =>
        pinnedRuleId is { } id && _byId.GetValueOrDefault(id) is { } pinned && pinned.DayType == dayType
            ? pinned
            : Find(dayType, departmentId, date);

    /// <summary>The rule with this internal ID, active or not.</summary>
    public OvertimeRule? FindById(long id) => _byId.GetValueOrDefault(id);

    private OvertimeRule? Latest(long? departmentId, DayType dayType, DateOnly date) =>
        _rules
            .Where(r => r.IsActive && r.SharesScopeWith(departmentId, dayType) && r.Covers(date))
            .OrderByDescending(r => r.EffectiveFrom)
            .FirstOrDefault();
}
