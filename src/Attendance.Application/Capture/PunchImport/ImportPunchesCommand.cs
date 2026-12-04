using Attendance.Application.Common.Files;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Capture;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Capture.PunchImport;

/// <summary>
/// Imports raw punches from a biometric device export, a .csv or .json file (FR-3.3). The import is
/// idempotent: a punch is identified by its employee and device record ID, so importing the same file
/// again, or an export that overlaps an earlier one, stores nothing twice. Each row is checked on its own:
/// valid rows are stored together and invalid ones come back as row errors. Only a problem with the file
/// itself fails the whole request.
/// </summary>
/// <remarks>
/// Columns (CSV header names, or JSON property names; case, spaces, <c>_</c> and <c>-</c> are ignored):
/// <list type="bullet">
/// <item><c>EmployeeCode</c> (required).</item>
/// <item><c>PunchTime</c> (required): Asia/Dhaka wall-clock time such as <c>2026-11-27 08:58:12</c> or
/// <c>2026-11-27T08:58</c>, or an instant with an offset such as <c>2026-11-27T02:58:12Z</c>.</item>
/// <item><c>PunchType</c> (optional): <c>In</c>, <c>Out</c>, <c>I</c>, <c>O</c> or <c>Unknown</c>; blank is Unknown.</item>
/// <item><c>DeviceId</c> (optional): the device that recorded the punch.</item>
/// <item><c>ExternalRef</c> (required): the device's record ID, unique on that device.</item>
/// </list>
/// A JSON file is an array of objects, or an object whose <c>punches</c> property is one.
/// </remarks>
/// <param name="IpAddress">The uploader's address, set by the API and stored on every imported punch.</param>
/// <param name="DryRun">Check the file and report what would be imported, storing nothing (screen 34's preview). Committing
/// sends the same file again without it; rows are idempotent, so a punch another import stored meanwhile is a duplicate.</param>
public sealed record ImportPunchesCommand(UploadedFile File, string IpAddress, bool DryRun = false) : ICommand<Result<PunchImportResult>>
{
    public override string ToString() => $"{nameof(ImportPunchesCommand)} {{ File = {File}, DryRun = {DryRun} }}";
}

public static class PunchImportLimits
{
    public const string CsvExtension = ".csv";
    public const string JsonExtension = ".json";

    public const long MaxFileBytes = 5 * 1024 * 1024;

    /// <summary>About two days of four punches each for the spec's 2,000 employees (§1.7).</summary>
    public const int MaxRows = 20_000;

    /// <summary>How far past the server clock a device's clock may run before its punches are refused as future ones.</summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    public static readonly DateOnly EarliestDate = new(2000, 1, 1);

    /// <summary>
    /// Content types browsers and device tools send for these files. Windows reports .csv as
    /// <c>application/vnd.ms-excel</c> when Excel is installed, so that one is allowed for .csv only.
    /// </summary>
    public static readonly IReadOnlySet<string> CsvContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "text/csv", "application/csv", "text/plain", "application/vnd.ms-excel",
    };

    public static readonly IReadOnlySet<string> JsonContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "application/json", "text/json", "text/plain",
    };
}

/// <summary>
/// Upload checks that need no content (spec §2.6): extension and MIME type on a whitelist, and a size cap.
/// The reader then checks the bytes are text in the format the extension claims.
/// </summary>
internal sealed class ImportPunchesCommandValidator : AbstractValidator<ImportPunchesCommand>
{
    public ImportPunchesCommandValidator()
    {
        RuleFor(c => c.File).NotNull();

        RuleFor(c => c.File.FileName)
            .Must(name => PunchExportFormats.FromFileName(name) is not null)
            .WithMessage("Upload a device export as a .csv or .json file.")
            .OverridePropertyName(nameof(ImportPunchesCommand.File))
            .When(c => c.File is not null);

        RuleFor(c => c.File)
            .Must(HaveMatchingContentType)
            .WithMessage("The file's content type doesn't match a .csv or .json file.")
            .When(c => c.File is not null && PunchExportFormats.FromFileName(c.File.FileName) is not null);

        RuleFor(c => c.File.Length)
            .InclusiveBetween(1, PunchImportLimits.MaxFileBytes)
            .WithMessage($"The file must be between 1 byte and {PunchImportLimits.MaxFileBytes / (1024 * 1024)} MB.")
            .OverridePropertyName(nameof(ImportPunchesCommand.File))
            .When(c => c.File is not null);

        RuleFor(c => c.IpAddress).NotEmpty().MaximumLength(PunchLog.IpAddressMaxLength);
    }

    private static bool HaveMatchingContentType(UploadedFile file)
    {
        // Parameters such as "; charset=utf-8" don't matter here.
        var contentType = file.ContentType?.Split(';', 2)[0].Trim() ?? string.Empty;
        return PunchExportFormats.FromFileName(file.FileName) switch
        {
            PunchExportFormat.Csv => PunchImportLimits.CsvContentTypes.Contains(contentType),
            PunchExportFormat.Json => PunchImportLimits.JsonContentTypes.Contains(contentType),
            _ => false,
        };
    }
}
