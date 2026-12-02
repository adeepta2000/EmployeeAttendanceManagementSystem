using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Organization;
using Attendance.Application.Organization.Abstractions;
using Attendance.Application.Overtime.Abstractions;
using Attendance.Application.Scheduling;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Overtime.Rules;

// OT rules are effective-dated and never rewritten (spec §3.2): a rule an OT record was calculated with keeps its
// terms, department, day type and start date for good, and always covers the dates of its records. Changing a rule
// from a date means adding a new rule from that date; the open-ended rule it replaces ends the day before. At most
// one active rule applies per department (or company default), day type and date.

/// <summary>Defines an OT rule (FR-5.1 to FR-5.5).</summary>
/// <param name="DepartmentId">PublicId of the department; null for the company-wide default.</param>
/// <param name="RoundingMinutes">The rounding step; 0 for none.</param>
/// <param name="RequiresPreApproval">Pre-approved mode (FR-5.5) for the department and day type.</param>
/// <param name="EffectiveTo">The last date it applies; null for open-ended.</param>
public sealed record CreateOvertimeRuleCommand(
    string Name,
    Guid? DepartmentId,
    DayType DayType,
    decimal Multiplier,
    int MinimumMinutes,
    int RoundingMinutes,
    OvertimeRoundingMode RoundingMode,
    int? DailyCapMinutes,
    int? MonthlyCapMinutes,
    bool RequiresPreApproval,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo)
    : ICommand<Result<OvertimeRuleDto>>, IOvertimeRuleFields;

/// <summary>
/// Replaces an OT rule. A rule no OT record uses yet may change in every way; one in use only in its name and end
/// date, and never so that one of its records falls outside it.
/// </summary>
public sealed record UpdateOvertimeRuleCommand(
    Guid PublicId,
    string Name,
    Guid? DepartmentId,
    DayType DayType,
    decimal Multiplier,
    int MinimumMinutes,
    int RoundingMinutes,
    OvertimeRoundingMode RoundingMode,
    int? DailyCapMinutes,
    int? MonthlyCapMinutes,
    bool RequiresPreApproval,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo)
    : ICommand<Result<OvertimeRuleDto>>, IOvertimeRuleFields;

/// <summary>Retires or restores a rule. A retired rule applies to no date processed afterwards; its records keep it.</summary>
public sealed record SetOvertimeRuleActiveCommand(Guid PublicId, bool IsActive) : ICommand<Result<OvertimeRuleDto>>;

/// <param name="DepartmentId">Only this department's rules.</param>
/// <param name="CompanyDefault">True for only the company-wide defaults, false for only department rules.</param>
/// <param name="EffectiveOn">Only rules whose range covers this date.</param>
public sealed record ListOvertimeRulesQuery(
    Guid? DepartmentId = null,
    bool? CompanyDefault = null,
    DayType? DayType = null,
    bool? IsActive = null,
    DateOnly? EffectiveOn = null)
    : IQuery<IReadOnlyList<OvertimeRuleDto>>;

public sealed record GetOvertimeRuleQuery(Guid PublicId) : IQuery<Result<OvertimeRuleDto>>;

/// <summary>
/// For each day type, the rule processing would use on <see cref="Date"/> for the department: its own, else the
/// company-wide default (FR-5.1, FR-5.5).
/// </summary>
/// <param name="DepartmentId">Null to see only the company defaults.</param>
public sealed record GetEffectiveOvertimeRulesQuery(Guid? DepartmentId, DateOnly Date) : IQuery<Result<IReadOnlyList<EffectiveOvertimeRuleDto>>>;

internal interface IOvertimeRuleFields
{
    string Name { get; }

    DayType DayType { get; }

    decimal Multiplier { get; }

    int MinimumMinutes { get; }

    int RoundingMinutes { get; }

    OvertimeRoundingMode RoundingMode { get; }

    int? DailyCapMinutes { get; }

    int? MonthlyCapMinutes { get; }

    bool RequiresPreApproval { get; }

    DateOnly EffectiveFrom { get; }

    DateOnly? EffectiveTo { get; }
}

internal static class OvertimeRuleRules
{
    public static void AddOvertimeRuleRules<T>(this AbstractValidator<T> validator)
        where T : IOvertimeRuleFields
    {
        validator.RuleFor(r => r.Name).MustBeName(OvertimeRule.NameMaxLength);
        validator.RuleFor(r => r.DayType).IsInEnum();
        validator.RuleFor(r => r.Multiplier)
            .Must(m => m > 0 && m <= OvertimeRule.MaxMultiplier && m == decimal.Round(m, 2))
            .WithMessage($"'{{PropertyName}}' must be above 0 and at most {OvertimeRule.MaxMultiplier}, to two decimals.");
        validator.RuleFor(r => r.MinimumMinutes).InclusiveBetween(0, OvertimeRule.MaxMinimumMinutes);
        validator.RuleFor(r => r.RoundingMinutes).InclusiveBetween(0, OvertimeRule.MaxRoundingMinutes);
        validator.RuleFor(r => r.RoundingMode).IsInEnum();
        validator.RuleFor(r => r.DailyCapMinutes)
            .InclusiveBetween(1, OvertimeRule.MaxDailyCapMinutes)
            .When(r => r.DailyCapMinutes.HasValue);
        validator.RuleFor(r => r.MonthlyCapMinutes)
            .InclusiveBetween(1, OvertimeRule.MaxMonthlyCapMinutes)
            .When(r => r.MonthlyCapMinutes.HasValue);
        validator.RuleFor(r => r.EffectiveFrom).MustBeScheduleDate();
        validator.RuleFor(r => r.EffectiveTo!.Value)
            .MustBeScheduleDate()
            .When(r => r.EffectiveTo.HasValue)
            .OverridePropertyName(nameof(IOvertimeRuleFields.EffectiveTo));
        validator.RuleFor(r => r.EffectiveTo)
            .GreaterThanOrEqualTo(r => r.EffectiveFrom)
            .When(r => r.EffectiveTo.HasValue)
            .WithMessage("The rule can't end before it starts.");
    }

    public static OvertimeTerms ToTerms(this IOvertimeRuleFields fields) => new(
        fields.Multiplier,
        fields.MinimumMinutes,
        fields.RoundingMinutes,
        fields.RoundingMode,
        fields.DailyCapMinutes,
        fields.MonthlyCapMinutes,
        fields.RequiresPreApproval);
}

internal sealed class CreateOvertimeRuleCommandValidator : AbstractValidator<CreateOvertimeRuleCommand>
{
    public CreateOvertimeRuleCommandValidator()
    {
        RuleFor(c => c.DepartmentId).NotEqual(Guid.Empty);
        this.AddOvertimeRuleRules();
    }
}

internal sealed class UpdateOvertimeRuleCommandValidator : AbstractValidator<UpdateOvertimeRuleCommand>
{
    public UpdateOvertimeRuleCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.DepartmentId).NotEqual(Guid.Empty);
        this.AddOvertimeRuleRules();
    }
}

internal sealed class SetOvertimeRuleActiveCommandValidator : AbstractValidator<SetOvertimeRuleActiveCommand>
{
    public SetOvertimeRuleActiveCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
    }
}

internal sealed class GetEffectiveOvertimeRulesQueryValidator : AbstractValidator<GetEffectiveOvertimeRulesQuery>
{
    public GetEffectiveOvertimeRulesQueryValidator()
    {
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        RuleFor(q => q.Date).MustBeScheduleDate();
    }
}

internal sealed class ListOvertimeRulesQueryValidator : AbstractValidator<ListOvertimeRulesQuery>
{
    public ListOvertimeRulesQueryValidator()
    {
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        RuleFor(q => q.DayType).IsInEnum();
    }
}

/// <summary>Resolves a department reference and checks a rule's dates against the other rules and its own records.</summary>
internal sealed class OvertimeRuleScheduler(IOvertimeRuleRepository rules, IDepartmentRepository departments)
{
    /// <summary>The department's internal ID (null for a company default), or an error if it doesn't exist or is retired.</summary>
    public async Task<Result<long?>> ResolveDepartmentAsync(Guid? departmentId, long? keepId, CancellationToken cancellationToken)
    {
        if (departmentId is not { } publicId)
        {
            return Result<long?>.Success(null);
        }

        var department = await departments.FindAsync(publicId, cancellationToken);
        if (department is null || (!department.IsActive && department.Id != keepId))
        {
            return OvertimeRuleErrors.DepartmentNotFound;
        }

        return department.Id;
    }

    /// <summary>
    /// Checks that no other active rule of the same department and day type applies on any date from
    /// <paramref name="from"/> to <paramref name="to"/>. With <paramref name="supersede"/>, an open-ended rule
    /// that starts earlier is ended the day before instead, provided none of its records is dated from then on.
    /// </summary>
    public async Task<Error?> MakeRoomAsync(
        OvertimeRule? self, long? departmentId, DayType dayType, DateOnly from, DateOnly? to, bool supersede, CancellationToken cancellationToken)
    {
        foreach (var other in await rules.ListActiveInScopeAsync(departmentId, dayType, cancellationToken))
        {
            if (ReferenceEquals(other, self) || !other.Overlaps(from, to))
            {
                continue;
            }

            if (!supersede || other.EffectiveTo is not null || other.EffectiveFrom >= from)
            {
                return OvertimeRuleErrors.Overlap(other);
            }

            if (await rules.FindRecordDateRangeAsync(other.Id, cancellationToken) is { Last: var last } && last >= from)
            {
                return OvertimeRuleErrors.History(other, last);
            }

            other.EndOn(from.AddDays(-1));
        }

        return null;
    }
}

internal sealed class CreateOvertimeRuleCommandHandler(
    IOvertimeRuleRepository rules,
    OvertimeRuleScheduler scheduler,
    IUnitOfWork unitOfWork)
    : ICommandHandler<CreateOvertimeRuleCommand, Result<OvertimeRuleDto>>
{
    public async Task<Result<OvertimeRuleDto>> HandleAsync(CreateOvertimeRuleCommand command, CancellationToken cancellationToken)
    {
        var department = await scheduler.ResolveDepartmentAsync(command.DepartmentId, keepId: null, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        var terms = command.ToTerms();
        if (OvertimeRule.FindProblem(command.DayType, terms, command.EffectiveFrom, command.EffectiveTo) is { } problem)
        {
            return OvertimeRuleErrors.Invalid(problem);
        }

        if (await scheduler.MakeRoomAsync(
                self: null, department.Value, command.DayType, command.EffectiveFrom, command.EffectiveTo, supersede: true, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        var rule = OvertimeRule.Create(command.Name, department.Value, command.DayType, terms, command.EffectiveFrom, command.EffectiveTo);
        rules.Add(rule);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return (await rules.FindAsync(rule.PublicId, cancellationToken))!.ToDto();
    }
}

internal sealed class UpdateOvertimeRuleCommandHandler(
    IOvertimeRuleRepository rules,
    OvertimeRuleScheduler scheduler,
    IUnitOfWork unitOfWork)
    : ICommandHandler<UpdateOvertimeRuleCommand, Result<OvertimeRuleDto>>
{
    public async Task<Result<OvertimeRuleDto>> HandleAsync(UpdateOvertimeRuleCommand command, CancellationToken cancellationToken)
    {
        var rule = await rules.FindAsync(command.PublicId, cancellationToken);
        if (rule is null)
        {
            return OvertimeRuleErrors.NotFound;
        }

        var department = await scheduler.ResolveDepartmentAsync(command.DepartmentId, keepId: rule.DepartmentId, cancellationToken);
        if (!department.IsSuccess)
        {
            return department.Error;
        }

        var terms = command.ToTerms();
        if (OvertimeRule.FindProblem(command.DayType, terms, command.EffectiveFrom, command.EffectiveTo) is { } problem)
        {
            return OvertimeRuleErrors.Invalid(problem);
        }

        // Never rewrite history: a rule in use keeps everything but its name and end date, and still covers
        // every date it was used on.
        var used = await rules.FindRecordDateRangeAsync(rule.Id, cancellationToken);
        if (used is { } range)
        {
            if (!rule.KeepsHistory(department.Value, command.DayType, terms, command.EffectiveFrom))
            {
                return OvertimeRuleErrors.InUse(range.First, range.Last);
            }

            if (command.EffectiveTo < range.Last)
            {
                return OvertimeRuleErrors.History(rule, range.Last);
            }
        }

        if (rule.IsActive && await scheduler.MakeRoomAsync(
                rule, department.Value, command.DayType, command.EffectiveFrom, command.EffectiveTo, supersede: false, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        if (used is null)
        {
            rule.Redefine(command.Name, department.Value, command.DayType, terms, command.EffectiveFrom, command.EffectiveTo);
        }
        else
        {
            rule.Rename(command.Name);
            rule.EndOn(command.EffectiveTo);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await rules.FindAsync(rule.PublicId, cancellationToken))!.ToDto();
    }
}

internal sealed class SetOvertimeRuleActiveCommandHandler(
    IOvertimeRuleRepository rules,
    OvertimeRuleScheduler scheduler,
    IUnitOfWork unitOfWork)
    : ICommandHandler<SetOvertimeRuleActiveCommand, Result<OvertimeRuleDto>>
{
    public async Task<Result<OvertimeRuleDto>> HandleAsync(SetOvertimeRuleActiveCommand command, CancellationToken cancellationToken)
    {
        var rule = await rules.FindAsync(command.PublicId, cancellationToken);
        if (rule is null)
        {
            return OvertimeRuleErrors.NotFound;
        }

        if (rule.IsActive == command.IsActive)
        {
            return rule.ToDto();
        }

        if (command.IsActive)
        {
            if (await scheduler.MakeRoomAsync(
                    rule, rule.DepartmentId, rule.DayType, rule.EffectiveFrom, rule.EffectiveTo, supersede: false, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            rule.Activate();
        }
        else
        {
            rule.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return rule.ToDto();
    }
}

internal sealed class ListOvertimeRulesQueryHandler(IOvertimeRuleRepository rules)
    : IQueryHandler<ListOvertimeRulesQuery, IReadOnlyList<OvertimeRuleDto>>
{
    public async Task<IReadOnlyList<OvertimeRuleDto>> HandleAsync(ListOvertimeRulesQuery query, CancellationToken cancellationToken) =>
        [.. (await rules.ListAsync(query, cancellationToken)).Select(r => r.ToDto())];
}

internal sealed class GetOvertimeRuleQueryHandler(IOvertimeRuleRepository rules)
    : IQueryHandler<GetOvertimeRuleQuery, Result<OvertimeRuleDto>>
{
    public async Task<Result<OvertimeRuleDto>> HandleAsync(GetOvertimeRuleQuery query, CancellationToken cancellationToken) =>
        await rules.FindAsync(query.PublicId, cancellationToken) is { } rule ? rule.ToDto() : OvertimeRuleErrors.NotFound;
}

internal sealed class GetEffectiveOvertimeRulesQueryHandler(IOvertimeRuleRepository rules, IDepartmentRepository departments)
    : IQueryHandler<GetEffectiveOvertimeRulesQuery, Result<IReadOnlyList<EffectiveOvertimeRuleDto>>>
{
    public async Task<Result<IReadOnlyList<EffectiveOvertimeRuleDto>>> HandleAsync(
        GetEffectiveOvertimeRulesQuery query, CancellationToken cancellationToken)
    {
        // A department ID that matches nothing (0) leaves only the company defaults.
        long departmentId = 0;
        if (query.DepartmentId is { } publicId)
        {
            var department = await departments.FindAsync(publicId, cancellationToken);
            if (department is null)
            {
                return OvertimeRuleErrors.DepartmentNotFound;
            }

            departmentId = department.Id;
        }

        var book = new OvertimeRuleBook(await rules.ListAllAsync(cancellationToken));
        return Enum.GetValues<DayType>()
            .Select(dayType => book.Find(dayType, departmentId, query.Date) is { } rule
                ? new EffectiveOvertimeRuleDto(dayType, rule.ToDto(), rule.DepartmentId is null)
                : new EffectiveOvertimeRuleDto(dayType, null, false))
            .ToList();
    }
}
