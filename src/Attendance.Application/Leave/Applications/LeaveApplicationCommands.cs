using Attendance.Application.Common.Files;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Leave;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Leave.Applications;

/// <summary>
/// The caller applies for leave for themselves (FR-6.3). It is checked as FR-6.4 asks (balance, overlap,
/// working days, notice, the leave type's policy and BR-08's locked periods), then its days are reserved on the
/// balance (BR-13) and it waits for the reporting manager (FR-6.5).
/// </summary>
/// <param name="IsHalfDayStart">The leave starts at mid-shift on the first day.</param>
/// <param name="IsHalfDayEnd">The employee is back at mid-shift on the last day.</param>
/// <param name="Attachment">An optional supporting document: PDF, PNG or JPEG, at most 5 MB.</param>
public sealed record SubmitLeaveApplicationCommand(
    Guid LeaveTypeId,
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsHalfDayStart,
    bool IsHalfDayEnd,
    string Reason,
    UploadedFile? Attachment)
    : ICommand<Result<LeaveApplicationDto>>
{
    // The reason may be medical: keep it out of logs.
    public override string ToString() =>
        $"{nameof(SubmitLeaveApplicationCommand)} {{ LeaveTypeId = {LeaveTypeId}, FromDate = {FromDate}, ToDate = {ToDate}, HasAttachment = {Attachment is not null} }}";
}

/// <summary>
/// Approves the caller's level of an application of an employee in their scope, never their own (BR-09). At the
/// last level its days move from pending to taken (BR-13) and its dates are recalculated as OnLeave (FR-6.6).
/// </summary>
public sealed record ApproveLeaveApplicationCommand(Guid PublicId, string? Comment) : ICommand<Result<LeaveApplicationDto>>;

/// <summary>Rejects an application waiting for a decision, saying why; its reserved days are given back.</summary>
public sealed record RejectLeaveApplicationCommand(Guid PublicId, string Comment) : ICommand<Result<LeaveApplicationDto>>
{
    public override string ToString() => $"{nameof(RejectLeaveApplicationCommand)} {{ PublicId = {PublicId} }}";
}

/// <summary>
/// Cancels a pending or approved application: the applicant's own, or one of an employee in scope by someone
/// holding leave.approve. Reserved or taken days are given back; cancelling approved leave needs a reason and
/// recalculates its dates (FR-6.7).
/// </summary>
public sealed record CancelLeaveApplicationCommand(Guid PublicId, string? Reason) : ICommand<Result<LeaveApplicationDto>>
{
    public override string ToString() => $"{nameof(CancelLeaveApplicationCommand)} {{ PublicId = {PublicId} }}";
}

/// <summary>The documents a leave application may carry (spec §2.6: whitelist, size cap, magic bytes).</summary>
public static class LeaveAttachmentRules
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];

    /// <summary>Allowed extensions, with the MIME type each must be sent as and the file signature it must start with.</summary>
    private static readonly Dictionary<string, (string ContentType, byte[] Signature)> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", PdfSignature),
        [".png"] = ("image/png", PngSignature),
        [".jpg"] = ("image/jpeg", JpegSignature),
        [".jpeg"] = ("image/jpeg", JpegSignature),
    };

    public const string AllowedDescription = "a PDF, PNG or JPEG file";

    /// <summary>The lower-case extension of an allowed file name, or null.</summary>
    public static string? FindExtension(string? fileName)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return Allowed.ContainsKey(extension) ? extension : null;
    }

    /// <summary>True when the declared MIME type is the one for the extension.</summary>
    public static bool IsContentTypeAllowed(string extension, string? contentType) =>
        Allowed.TryGetValue(extension, out var allowed)
        && string.Equals(contentType?.Split(';')[0].Trim(), allowed.ContentType, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the bytes start with the extension's file signature.</summary>
    public static bool HasSignature(string extension, ReadOnlySpan<byte> content) =>
        Allowed.TryGetValue(extension, out var allowed) && content.StartsWith(allowed.Signature);

    /// <summary>The MIME type a stored file is served as.</summary>
    public static string ContentTypeOf(string path) =>
        Allowed.TryGetValue(Path.GetExtension(path), out var allowed) ? allowed.ContentType : "application/octet-stream";
}

internal sealed class SubmitLeaveApplicationCommandValidator : AbstractValidator<SubmitLeaveApplicationCommand>
{
    public SubmitLeaveApplicationCommandValidator()
    {
        RuleFor(c => c.LeaveTypeId).NotEmpty();
        RuleFor(c => c.FromDate).InclusiveBetween(new DateOnly(LeaveYear.Earliest, 1, 1), new DateOnly(LeaveYear.Latest, 12, 31));
        RuleFor(c => c.ToDate)
            .GreaterThanOrEqualTo(c => c.FromDate).WithMessage("'To Date' must be on or after the first day.")
            .Must((c, to) => to.DayNumber - c.FromDate.DayNumber < LeaveDayCounter.MaxRangeDays)
            .WithMessage($"One application can cover at most {LeaveDayCounter.MaxRangeDays} days.");
        RuleFor(c => c.IsHalfDayEnd)
            .Must((c, end) => !(end && c.IsHalfDayStart && c.FromDate == c.ToDate))
            .WithMessage("A one-day application is a half day in the morning or the afternoon, not both.");
        RuleFor(c => c.Reason)
            .NotEmpty()
            .Must(r => r.Trim().Length <= LeaveApplication.ReasonMaxLength)
            .WithMessage($"'Reason' must be {LeaveApplication.ReasonMaxLength} characters or fewer.");

        When(c => c.Attachment is not null, () =>
        {
            RuleFor(c => c.Attachment!.FileName)
                .Must(name => LeaveAttachmentRules.FindExtension(name) is not null)
                .WithMessage($"The attachment must be {LeaveAttachmentRules.AllowedDescription}.")
                .OverridePropertyName(nameof(SubmitLeaveApplicationCommand.Attachment));
            RuleFor(c => c.Attachment!)
                .Must(file => LeaveAttachmentRules.FindExtension(file.FileName) is not { } extension
                    || LeaveAttachmentRules.IsContentTypeAllowed(extension, file.ContentType))
                .WithMessage("The attachment's type doesn't match its extension.")
                .OverridePropertyName(nameof(SubmitLeaveApplicationCommand.Attachment));
            RuleFor(c => c.Attachment!.Length)
                .InclusiveBetween(1, LeaveAttachmentRules.MaxBytes)
                .WithMessage($"The attachment must be between 1 byte and {LeaveAttachmentRules.MaxBytes / (1024 * 1024)} MB.")
                .OverridePropertyName(nameof(SubmitLeaveApplicationCommand.Attachment));
        });
    }
}

internal sealed class ApproveLeaveApplicationCommandValidator : AbstractValidator<ApproveLeaveApplicationCommand>
{
    public ApproveLeaveApplicationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Comment).MaximumLength(LeaveApplication.CommentMaxLength);
    }
}

internal sealed class RejectLeaveApplicationCommandValidator : AbstractValidator<RejectLeaveApplicationCommand>
{
    public RejectLeaveApplicationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Comment)
            .NotEmpty().WithMessage("Say why the application is rejected.")
            .MaximumLength(LeaveApplication.CommentMaxLength);
    }
}

internal sealed class CancelLeaveApplicationCommandValidator : AbstractValidator<CancelLeaveApplicationCommand>
{
    public CancelLeaveApplicationCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Reason).MaximumLength(LeaveApplication.CommentMaxLength);
    }
}
