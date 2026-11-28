using Attendance.Application.Common.Messaging;
using Attendance.Application.Scheduling;
using Attendance.Domain.Capture;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Capture.Regularizations;

/// <summary>
/// The caller asks to correct a missed or wrong punch on one of their own attendance dates (FR-3.5). It
/// stays pending until someone else approves it (BR-09), and only then affects attendance. The raw
/// punches are never changed (BR-10). One pending request per date: change it rather than raising another.
/// </summary>
/// <param name="RequestedInLocal">The right in time, Asia/Dhaka wall-clock without an offset; null to leave the in punch alone.</param>
/// <param name="RequestedOutLocal">The right out time; on the next day for a night shift (BR-12).</param>
public sealed record RaiseRegularizationCommand(
    DateOnly AttendanceDate,
    DateTime? RequestedInLocal,
    DateTime? RequestedOutLocal,
    string Reason)
    : ICommand<Result<RegularizationDto>>;

/// <summary>The requester changes a pending request's times or reason. The date can't change.</summary>
public sealed record UpdateRegularizationCommand(
    Guid PublicId,
    DateTime? RequestedInLocal,
    DateTime? RequestedOutLocal,
    string Reason)
    : ICommand<Result<RegularizationDto>>;

/// <summary>The requester withdraws a pending request.</summary>
public sealed record CancelRegularizationCommand(Guid PublicId) : ICommand<Result<RegularizationDto>>;

/// <summary>
/// Approves a pending request of an employee in the caller's scope, not their own (BR-09). Processing then
/// applies the requested times over the raw punches, so the date is queued for recalculation.
/// </summary>
public sealed record ApproveRegularizationCommand(Guid PublicId, string? Comment) : ICommand<Result<RegularizationDto>>;

/// <summary>Rejects a pending request of an employee in the caller's scope, not their own (BR-09), saying why.</summary>
public sealed record RejectRegularizationCommand(Guid PublicId, string Comment) : ICommand<Result<RegularizationDto>>;

internal static class RegularizationValidationRules
{
    public static void AddTimeRules<T>(
        this AbstractValidator<T> validator,
        Func<T, DateTime?> requestedIn,
        Func<T, DateTime?> requestedOut,
        Func<T, string> reason)
    {
        validator.RuleFor(c => requestedIn(c))
            .Must(t => t is null || t.Value.Kind == DateTimeKind.Unspecified)
            .WithMessage("Give the in time as a local time without a time zone, e.g. 2026-11-27T09:00:00.")
            .OverridePropertyName("RequestedInLocal");

        validator.RuleFor(c => requestedOut(c))
            .Must(t => t is null || t.Value.Kind == DateTimeKind.Unspecified)
            .WithMessage("Give the out time as a local time without a time zone, e.g. 2026-11-27T18:00:00.")
            .OverridePropertyName("RequestedOutLocal");

        validator.RuleFor(c => requestedOut(c))
            .NotNull()
            .When(c => requestedIn(c) is null)
            .WithMessage("Give the in time, the out time or both.")
            .OverridePropertyName("RequestedOutLocal");

        validator.RuleFor(c => reason(c))
            .NotEmpty()
            .Must(r => r.Trim().Length <= AttendanceRegularization.ReasonMaxLength)
            .WithMessage($"'Reason' must be {AttendanceRegularization.ReasonMaxLength} characters or fewer.")
            .OverridePropertyName("Reason");
    }
}

internal sealed class RaiseRegularizationCommandValidator : AbstractValidator<RaiseRegularizationCommand>
{
    public RaiseRegularizationCommandValidator()
    {
        RuleFor(c => c.AttendanceDate).MustBeScheduleDate();
        this.AddTimeRules(c => c.RequestedInLocal, c => c.RequestedOutLocal, c => c.Reason);
    }
}

internal sealed class UpdateRegularizationCommandValidator : AbstractValidator<UpdateRegularizationCommand>
{
    public UpdateRegularizationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        this.AddTimeRules(c => c.RequestedInLocal, c => c.RequestedOutLocal, c => c.Reason);
    }
}

internal sealed class CancelRegularizationCommandValidator : AbstractValidator<CancelRegularizationCommand>
{
    public CancelRegularizationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
    }
}

internal sealed class ApproveRegularizationCommandValidator : AbstractValidator<ApproveRegularizationCommand>
{
    public ApproveRegularizationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Comment).MaximumLength(AttendanceRegularization.CommentMaxLength);
    }
}

internal sealed class RejectRegularizationCommandValidator : AbstractValidator<RejectRegularizationCommand>
{
    public RejectRegularizationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Comment)
            .NotEmpty().WithMessage("Say why the request is rejected.")
            .MaximumLength(AttendanceRegularization.CommentMaxLength);
    }
}
