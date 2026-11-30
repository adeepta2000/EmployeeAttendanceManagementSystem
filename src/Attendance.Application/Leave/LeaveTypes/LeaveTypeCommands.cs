using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Organization;
using Attendance.Application.Organization.Abstractions;
using Attendance.Domain.Leave;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Leave.LeaveTypes;

/// <summary>Defines a leave type and its policy (FR-6.1).</summary>
/// <param name="AttachmentRequiredAfterDays">With <paramref name="RequiresAttachment"/>: only applications of more days need it; null for all.</param>
/// <param name="NoticeDays">Calendar days' notice; 0 also allows applying after the first day (sick leave).</param>
/// <param name="RequiresHrApproval">HR approves after the reporting manager (FR-6.5).</param>
public sealed record CreateLeaveTypeCommand(
    string Code,
    string Name,
    decimal AnnualEntitlementDays,
    bool IsPaid,
    bool AllowCarryForward,
    decimal MaxCarryForwardDays,
    bool RequiresAttachment,
    int? AttachmentRequiredAfterDays,
    decimal? MinDaysPerApplication,
    decimal? MaxDaysPerApplication,
    int NoticeDays,
    bool AllowHalfDay,
    bool RequiresHrApproval)
    : ICommand<Result<LeaveTypeDto>>, ILeaveTypeFields;

/// <summary>Replaces a leave type's policy. Applications already submitted keep their days and approval path.</summary>
public sealed record UpdateLeaveTypeCommand(
    Guid PublicId,
    string Code,
    string Name,
    decimal AnnualEntitlementDays,
    bool IsPaid,
    bool AllowCarryForward,
    decimal MaxCarryForwardDays,
    bool RequiresAttachment,
    int? AttachmentRequiredAfterDays,
    decimal? MinDaysPerApplication,
    decimal? MaxDaysPerApplication,
    int NoticeDays,
    bool AllowHalfDay,
    bool RequiresHrApproval)
    : ICommand<Result<LeaveTypeDto>>, ILeaveTypeFields;

/// <summary>Retires or restores a leave type. A retired type takes no new applications; existing ones carry on.</summary>
public sealed record SetLeaveTypeActiveCommand(Guid PublicId, bool IsActive) : ICommand<Result<LeaveTypeDto>>;

internal interface ILeaveTypeFields
{
    string Code { get; }

    string Name { get; }

    decimal AnnualEntitlementDays { get; }

    bool IsPaid { get; }

    bool AllowCarryForward { get; }

    decimal MaxCarryForwardDays { get; }

    bool RequiresAttachment { get; }

    int? AttachmentRequiredAfterDays { get; }

    decimal? MinDaysPerApplication { get; }

    decimal? MaxDaysPerApplication { get; }

    int NoticeDays { get; }

    bool AllowHalfDay { get; }

    bool RequiresHrApproval { get; }
}

internal static class LeaveTypeRules
{
    public static void AddLeaveTypeRules<T>(this AbstractValidator<T> validator)
        where T : ILeaveTypeFields
    {
        validator.RuleFor(t => t.Code).MustBeCode(LeaveType.CodeMaxLength);
        validator.RuleFor(t => t.Name).MustBeName(LeaveType.NameMaxLength);
        validator.RuleFor(t => t.AnnualEntitlementDays).MustBeDays();
        validator.RuleFor(t => t.MaxCarryForwardDays).MustBeDays();
        validator.RuleFor(t => t.MaxCarryForwardDays)
            .Equal(0)
            .When(t => !t.AllowCarryForward)
            .WithMessage("Without carry-forward the most days carried forward must be 0.");

        validator.RuleFor(t => t.AttachmentRequiredAfterDays)
            .InclusiveBetween(0, (int)LeaveType.MaxDays)
            .When(t => t.AttachmentRequiredAfterDays.HasValue);
        validator.RuleFor(t => t.AttachmentRequiredAfterDays)
            .Null()
            .When(t => !t.RequiresAttachment)
            .WithMessage("Set the attachment threshold only when the leave type requires an attachment.");

        validator.RuleFor(t => t.MinDaysPerApplication!.Value)
            .MustBeHalfDays()
            .GreaterThan(0)
            .When(t => t.MinDaysPerApplication.HasValue)
            .OverridePropertyName(nameof(ILeaveTypeFields.MinDaysPerApplication));
        validator.RuleFor(t => t.MaxDaysPerApplication!.Value)
            .MustBeHalfDays()
            .GreaterThan(0)
            .When(t => t.MaxDaysPerApplication.HasValue)
            .OverridePropertyName(nameof(ILeaveTypeFields.MaxDaysPerApplication));
        validator.RuleFor(t => t.MaxDaysPerApplication)
            .GreaterThanOrEqualTo(t => t.MinDaysPerApplication)
            .When(t => t.MinDaysPerApplication.HasValue && t.MaxDaysPerApplication.HasValue)
            .WithMessage("The most days per application can't be fewer than the fewest.");
        validator.RuleFor(t => t.MinDaysPerApplication)
            .Must(min => min is null || min % 1 == 0)
            .When(t => !t.AllowHalfDay)
            .WithMessage("Without half days the fewest days per application must be whole days.");

        validator.RuleFor(t => t.NoticeDays).InclusiveBetween(0, LeaveType.MaxNoticeDays);
    }

    public static IRuleBuilderOptions<T, decimal> MustBeDays<T>(this IRuleBuilder<T, decimal> rule) =>
        rule.Must(days => days >= 0 && days <= LeaveType.MaxDays && days == decimal.Round(days, 2))
            .WithMessage($"'{{PropertyName}}' must be from 0 to {LeaveType.MaxDays}, to two decimals.");

    public static IRuleBuilderOptions<T, decimal> MustBeHalfDays<T>(this IRuleBuilder<T, decimal> rule) =>
        rule.Must(days => days <= LeaveType.MaxDays && days % LeaveDayCounter.HalfDay == 0)
            .WithMessage($"'{{PropertyName}}' must be a whole or half number of days, at most {LeaveType.MaxDays}.");

    /// <summary>Copies the fields onto a leave type, normalized as stored. Validation must have passed.</summary>
    public static void Apply(this LeaveType leaveType, ILeaveTypeFields fields)
    {
        leaveType.Code = OrgCodes.Normalize(fields.Code);
        leaveType.Name = fields.Name.Trim();
        leaveType.AnnualEntitlementDays = fields.AnnualEntitlementDays;
        leaveType.IsPaid = fields.IsPaid;
        leaveType.AllowCarryForward = fields.AllowCarryForward;
        leaveType.MaxCarryForwardDays = fields.AllowCarryForward ? fields.MaxCarryForwardDays : 0;
        leaveType.RequiresAttachment = fields.RequiresAttachment;
        leaveType.AttachmentRequiredAfterDays = fields.RequiresAttachment ? fields.AttachmentRequiredAfterDays : null;
        leaveType.MinDaysPerApplication = fields.MinDaysPerApplication;
        leaveType.MaxDaysPerApplication = fields.MaxDaysPerApplication;
        leaveType.NoticeDays = fields.NoticeDays;
        leaveType.AllowHalfDay = fields.AllowHalfDay;
        leaveType.RequiresHrApproval = fields.RequiresHrApproval;
    }
}

internal sealed class CreateLeaveTypeCommandValidator : AbstractValidator<CreateLeaveTypeCommand>
{
    public CreateLeaveTypeCommandValidator() => this.AddLeaveTypeRules();
}

internal sealed class UpdateLeaveTypeCommandValidator : AbstractValidator<UpdateLeaveTypeCommand>
{
    public UpdateLeaveTypeCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        this.AddLeaveTypeRules();
    }
}

internal sealed class SetLeaveTypeActiveCommandValidator : AbstractValidator<SetLeaveTypeActiveCommand>
{
    public SetLeaveTypeActiveCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
    }
}

internal sealed class CreateLeaveTypeCommandHandler(IMasterDataRepository<LeaveType> leaveTypes, IUnitOfWork unitOfWork)
    : ICommandHandler<CreateLeaveTypeCommand, Result<LeaveTypeDto>>
{
    public async Task<Result<LeaveTypeDto>> HandleAsync(CreateLeaveTypeCommand command, CancellationToken cancellationToken)
    {
        var code = OrgCodes.Normalize(command.Code);
        if (await leaveTypes.CodeExistsAsync(code, cancellationToken))
        {
            return LeaveTypeErrors.CodeTaken(code);
        }

        var leaveType = new LeaveType { Code = code, Name = string.Empty };
        leaveType.Apply(command);
        leaveTypes.Add(leaveType);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return leaveType.ToDto();
    }
}

internal sealed class UpdateLeaveTypeCommandHandler(IMasterDataRepository<LeaveType> leaveTypes, IUnitOfWork unitOfWork)
    : ICommandHandler<UpdateLeaveTypeCommand, Result<LeaveTypeDto>>
{
    public async Task<Result<LeaveTypeDto>> HandleAsync(UpdateLeaveTypeCommand command, CancellationToken cancellationToken)
    {
        var leaveType = await leaveTypes.FindAsync(command.PublicId, cancellationToken);
        if (leaveType is null)
        {
            return LeaveTypeErrors.NotFound;
        }

        var code = OrgCodes.Normalize(command.Code);
        if (code != leaveType.Code && await leaveTypes.CodeExistsAsync(code, cancellationToken))
        {
            return LeaveTypeErrors.CodeTaken(code);
        }

        leaveType.Apply(command);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return leaveType.ToDto();
    }
}

internal sealed class SetLeaveTypeActiveCommandHandler(IMasterDataRepository<LeaveType> leaveTypes, IUnitOfWork unitOfWork)
    : ICommandHandler<SetLeaveTypeActiveCommand, Result<LeaveTypeDto>>
{
    public async Task<Result<LeaveTypeDto>> HandleAsync(SetLeaveTypeActiveCommand command, CancellationToken cancellationToken)
    {
        var leaveType = await leaveTypes.FindAsync(command.PublicId, cancellationToken);
        if (leaveType is null)
        {
            return LeaveTypeErrors.NotFound;
        }

        if (leaveType.IsActive != command.IsActive)
        {
            leaveType.IsActive = command.IsActive;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return leaveType.ToDto();
    }
}

/// <param name="IsActive">Only active (true) or retired (false) types; null for all.</param>
public sealed record ListLeaveTypesQuery(bool? IsActive) : IQuery<IReadOnlyList<LeaveTypeDto>>;

public sealed record GetLeaveTypeQuery(Guid PublicId) : IQuery<Result<LeaveTypeDto>>;

internal sealed class ListLeaveTypesQueryHandler(IMasterDataRepository<LeaveType> leaveTypes)
    : IQueryHandler<ListLeaveTypesQuery, IReadOnlyList<LeaveTypeDto>>
{
    public async Task<IReadOnlyList<LeaveTypeDto>> HandleAsync(ListLeaveTypesQuery query, CancellationToken cancellationToken) =>
        [.. (await leaveTypes.ListAsync(query.IsActive, cancellationToken)).Select(t => t.ToDto())];
}

internal sealed class GetLeaveTypeQueryHandler(IMasterDataRepository<LeaveType> leaveTypes)
    : IQueryHandler<GetLeaveTypeQuery, Result<LeaveTypeDto>>
{
    public async Task<Result<LeaveTypeDto>> HandleAsync(GetLeaveTypeQuery query, CancellationToken cancellationToken) =>
        await leaveTypes.FindAsync(query.PublicId, cancellationToken) is { } leaveType
            ? leaveType.ToDto()
            : LeaveTypeErrors.NotFound;
}
