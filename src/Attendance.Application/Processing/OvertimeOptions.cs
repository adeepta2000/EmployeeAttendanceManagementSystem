using Attendance.Application.Processing.Abstractions;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;

namespace Attendance.Application.Processing;

/// <summary>
/// The company-wide OT rules, one per day type, from configuration (section <c>Overtime</c>). An interim
/// source until the effective-dated, per-department <c>OvertimeRules</c> table arrives with the OT module
/// (Phase 5); the values are configuration, never code (FR-5.1).
/// </summary>
public sealed class OvertimeOptions
{
    public const string SectionName = "Overtime";

    public const string ValidationMessage =
        "Overtime rules need a multiplier above 0 and no negative minutes; the rounding mode must be Down or Nearest.";

    public OvertimeRuleOptions? Working { get; set; }

    public OvertimeRuleOptions? WeeklyOff { get; set; }

    public OvertimeRuleOptions? Holiday { get; set; }

    public bool IsValid => new[] { Working, WeeklyOff, Holiday }.All(rule => rule is null || rule.IsValid);
}

public sealed class OvertimeRuleOptions
{
    public decimal Multiplier { get; set; }

    public int MinimumMinutes { get; set; }

    public int RoundingMinutes { get; set; }

    public OvertimeRoundingMode RoundingMode { get; set; } = OvertimeRoundingMode.Down;

    /// <summary>Null or 0 for no daily cap.</summary>
    public int? DailyCapMinutes { get; set; }

    internal bool IsValid =>
        Multiplier > 0
        && MinimumMinutes >= 0
        && RoundingMinutes >= 0
        && Enum.IsDefined(RoundingMode)
        && DailyCapMinutes is null or >= 0;

    internal OvertimeTerms ToTerms() =>
        new(Multiplier, MinimumMinutes, RoundingMinutes, RoundingMode, DailyCapMinutes is > 0 ? DailyCapMinutes : null);
}

/// <summary>Serves <see cref="OvertimeOptions"/>: the same rule for every department and date.</summary>
internal sealed class ConfiguredOvertimeRuleProvider : IOvertimeRuleProvider
{
    private readonly Dictionary<DayType, OvertimeTerms> _rules = [];

    public ConfiguredOvertimeRuleProvider(Microsoft.Extensions.Options.IOptions<OvertimeOptions> options)
    {
        var value = options.Value;
        Add(DayType.Working, value.Working);
        Add(DayType.WeeklyOff, value.WeeklyOff);
        Add(DayType.Holiday, value.Holiday);
    }

    public OvertimeTerms? Find(DayType dayType, long departmentId, DateOnly date) => _rules.GetValueOrDefault(dayType);

    private void Add(DayType dayType, OvertimeRuleOptions? rule)
    {
        if (rule is not null)
        {
            _rules[dayType] = rule.ToTerms();
        }
    }
}
