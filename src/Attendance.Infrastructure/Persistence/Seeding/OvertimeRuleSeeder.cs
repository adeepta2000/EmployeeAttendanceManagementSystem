using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Attendance.Infrastructure.Persistence.Seeding;

/// <summary>
/// The company-wide OT rules a new database starts with, one per day type (section <c>Overtime</c>). They are
/// seeded once, into an empty OvertimeRules table; from then on the rules belong to HR (screen: OT rules), and
/// this section is never read again (FR-5.1: the values are configuration, never code).
/// </summary>
public sealed class OvertimeDefaultsOptions
{
    public const string SectionName = "Overtime";

    public const string ValidationMessage =
        "Overtime defaults need a multiplier above 0 and at most 99.99, no negative minutes, positive caps, and a rounding mode of Down or Nearest.";

    /// <summary>The date the seeded rules apply from; early enough to cover any date processed.</summary>
    public DateOnly EffectiveFrom { get; set; } = new(2000, 1, 1);

    public OvertimeDefaultOptions? Working { get; set; }

    public OvertimeDefaultOptions? WeeklyOff { get; set; }

    public OvertimeDefaultOptions? Holiday { get; set; }

    public bool IsValid => Rules().All(r => r.Options.IsValid(r.DayType, EffectiveFrom));

    internal IEnumerable<(DayType DayType, OvertimeDefaultOptions Options)> Rules()
    {
        if (Working is not null)
        {
            yield return (DayType.Working, Working);
        }

        if (WeeklyOff is not null)
        {
            yield return (DayType.WeeklyOff, WeeklyOff);
        }

        if (Holiday is not null)
        {
            yield return (DayType.Holiday, Holiday);
        }
    }
}

public sealed class OvertimeDefaultOptions
{
    public decimal Multiplier { get; set; }

    public int MinimumMinutes { get; set; }

    public int RoundingMinutes { get; set; }

    public OvertimeRoundingMode RoundingMode { get; set; } = OvertimeRoundingMode.Down;

    /// <summary>Null for no daily cap.</summary>
    public int? DailyCapMinutes { get; set; }

    /// <summary>Null for no monthly cap.</summary>
    public int? MonthlyCapMinutes { get; set; }

    internal OvertimeTerms ToTerms() =>
        new(Multiplier, MinimumMinutes, RoundingMinutes, RoundingMode, DailyCapMinutes, MonthlyCapMinutes, RequiresPreApproval: false);

    internal bool IsValid(DayType dayType, DateOnly from) => OvertimeRule.FindProblem(dayType, ToTerms(), from, null) is null;
}

/// <summary>Seeds <see cref="OvertimeDefaultsOptions"/> as the company-default rules when no OT rule exists yet. Idempotent.</summary>
public sealed class OvertimeRuleSeeder(AttendanceDbContext db, IOptions<OvertimeDefaultsOptions> options, ILogger<OvertimeRuleSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.OvertimeRules.AnyAsync(cancellationToken))
        {
            return;
        }

        var defaults = options.Value;
        var rules = defaults.Rules()
            .Select(r => OvertimeRule.Create(
                $"Company default ({Describe(r.DayType)})", departmentId: null, r.DayType, r.Options.ToTerms(), defaults.EffectiveFrom, effectiveTo: null))
            .ToList();
        if (rules.Count == 0)
        {
            return;
        }

        db.OvertimeRules.AddRange(rules);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded {Count} company-default overtime rules", rules.Count);
    }

    private static string Describe(DayType dayType) => dayType switch
    {
        DayType.WeeklyOff => "weekly off",
        DayType.Holiday => "holiday",
        _ => "working day",
    };
}
