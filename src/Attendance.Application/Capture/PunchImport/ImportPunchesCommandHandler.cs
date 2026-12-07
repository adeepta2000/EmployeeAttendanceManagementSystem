using System.Globalization;
using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Common.Events;
using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Organization;
using Attendance.Application.Periods;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;
using Attendance.Shared.Results;
using Microsoft.Extensions.Logging;
using Columns = Attendance.Application.Capture.PunchImport.PunchExportReader.Columns;

namespace Attendance.Application.Capture.PunchImport;

internal sealed class ImportPunchesCommandHandler(
    IPunchLogRepository punches,
    EmployeeScopeResolver scopes,
    IUserContextService userContext,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    IDomainEventDispatcher domainEvents,
    TimeProvider timeProvider,
    ILogger<ImportPunchesCommandHandler> logger)
    : ICommandHandler<ImportPunchesCommand, Result<PunchImportResult>>
{
    // A concurrent import of an overlapping file can store one of our punches between our read of the
    // stored references and our save; the unique index then refuses the whole save, and we look again.
    private const int MaxAttempts = 3;

    // Asia/Dhaka wall-clock times, as devices record them.
    private static readonly string[] LocalFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
    ];

    // Instants with a UTC offset or Z.
    private static readonly string[] OffsetFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd HH:mm:ssK", "yyyy-MM-dd HH:mm:ss.FFFFFFFK",
    ];

    public async Task<Result<PunchImportResult>> HandleAsync(ImportPunchesCommand command, CancellationToken cancellationToken)
    {
        var read = await PunchExportReader.ReadAsync(command.File, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error;
        }

        var export = read.Value;
        var errors = new List<PunchImportError>(export.RowErrors);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        var parsed = new List<ParsedRow>(export.Rows.Count);
        foreach (var row in export.Rows)
        {
            var rowErrors = Parse(row, nowUtc, out var candidate);
            if (rowErrors.Count > 0)
            {
                errors.AddRange(rowErrors);
            }
            else
            {
                parsed.Add(candidate!);
            }
        }

        // Employees outside the caller's scope read as unknown codes, like everywhere else (FR-8.3).
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var self = (await userContext.GetCurrentAsync(cancellationToken)).EmployeeId;
        var employees = (await punches.FindImportEmployeesAsync([.. parsed.Select(p => p.EmployeeCode).Distinct()], cancellationToken))
            .Where(e => scope.Includes(e.Id))
            .ToDictionary(e => e.EmployeeCode, StringComparer.OrdinalIgnoreCase);

        var accepted = new List<(ParsedRow Row, PunchImportEmployee Employee)>(parsed.Count);
        foreach (var row in parsed)
        {
            if (!employees.TryGetValue(row.EmployeeCode, out var employee))
            {
                errors.Add(row.Error(Columns.EmployeeCode, $"No employee has the code '{row.EmployeeCode}'."));
                continue;
            }

            // Separation of duties (BR-09, FR-3.5): a correction to your own attendance is a regularization that
            // someone else approves, never an import you run yourself.
            if (employee.Id == self)
            {
                errors.Add(row.Error(Columns.EmployeeCode, "You can't import your own punches. Raise a regularization instead."));
                continue;
            }

            var localDate = DateOnly.FromDateTime(BusinessTime.ToLocal(row.PunchTimeUtc));
            if (localDate < employee.JoiningDate)
            {
                errors.Add(row.Error(Columns.PunchTime, $"The punch is before the employee joined on {employee.JoiningDate:yyyy-MM-dd}."));
                continue;
            }

            if (employee.SeparationDate is { } separation && localDate > separation)
            {
                errors.Add(row.Error(Columns.PunchTime, $"The punch is after the employee's separation date, {separation:yyyy-MM-dd}."));
                continue;
            }

            accepted.Add((row, employee));
        }

        accepted = await RefuseLockedAsync(accepted, errors, cancellationToken);
        var failed = errors.Select(e => e.RowNumber).Distinct().Count();

        if (command.DryRun)
        {
            return await PreviewAsync(export.TotalRows, accepted, failed, errors, cancellationToken);
        }

        var (imported, duplicates) = await StoreAsync(accepted, command.IpAddress, cancellationToken);

        logger.LogInformation(
            "Punch import: {TotalRows} rows, {Imported} imported, {Duplicates} duplicates skipped, {Failed} failed",
            export.TotalRows, imported.Count, duplicates, failed);

        await RequestRecalculationAsync(imported, cancellationToken);

        var importedDates = imported.Select(p => DateOnly.FromDateTime(p.PunchTimeLocal)).ToList();
        return new PunchImportResult(
            export.TotalRows,
            imported.Count,
            duplicates,
            failed,
            [.. errors.OrderBy(e => e.RowNumber)],
            DryRun: false,
            FromDate: importedDates.Count == 0 ? null : importedDates.Min(),
            ToDate: importedDates.Count == 0 ? null : importedDates.Max(),
            Employees: imported.Select(p => p.EmployeeId).Distinct().Count(),
            Preview: []);
    }

    /// <summary>
    /// The preview (screen 34): every check of a real import, and which accepted rows are already stored, but no save
    /// and no recalculation.
    /// </summary>
    private async Task<PunchImportResult> PreviewAsync(
        int totalRows,
        IReadOnlyList<(ParsedRow Row, PunchImportEmployee Employee)> accepted,
        int failed,
        List<PunchImportError> errors,
        CancellationToken cancellationToken)
    {
        IReadOnlySet<(long EmployeeId, string ExternalRef)> stored = accepted.Count == 0
            ? new HashSet<(long EmployeeId, string ExternalRef)>()
            : await punches.FindExistingExternalRefsAsync([.. accepted.Select(a => (a.Employee.Id, a.Row.ExternalRef)).Distinct()], cancellationToken);

        // The first occurrence of a punch not stored yet is new; a repeat in the file, or one stored before, is a duplicate.
        var seen = new HashSet<(long, string)>();
        var fresh = new List<(ParsedRow Row, PunchImportEmployee Employee)>();
        var preview = new List<PunchImportPreviewRow>();
        foreach (var (row, employee) in accepted.OrderBy(a => a.Row.RowNumber))
        {
            var key = (employee.Id, row.ExternalRef);
            var isNew = !stored.Contains(key) && seen.Add(key);
            if (isNew)
            {
                fresh.Add((row, employee));
            }

            if (preview.Count < PunchImportResult.PreviewRows)
            {
                preview.Add(new PunchImportPreviewRow(
                    row.RowNumber, employee.EmployeeCode, employee.FullName, BusinessTime.ToLocal(row.PunchTimeUtc),
                    row.PunchType, row.DeviceId, !isNew));
            }
        }

        var dates = fresh.Select(a => DateOnly.FromDateTime(BusinessTime.ToLocal(a.Row.PunchTimeUtc))).ToList();
        return new PunchImportResult(
            totalRows,
            fresh.Count,
            accepted.Count - fresh.Count,
            failed,
            [.. errors.OrderBy(e => e.RowNumber)],
            DryRun: true,
            FromDate: dates.Count == 0 ? null : dates.Min(),
            ToDate: dates.Count == 0 ? null : dates.Max(),
            Employees: fresh.Select(a => a.Employee.Id).Distinct().Count(),
            Preview: preview);
    }

    /// <summary>
    /// FR-10.1: a punch dated in a locked month is a row error, like any other refused row; the rest still import.
    /// A punch in the first hours of a month may belong to the night shift that started on the last day of the
    /// month before (BR-12): processing skips locked dates, so it can't change that day either.
    /// </summary>
    private async Task<List<(ParsedRow Row, PunchImportEmployee Employee)>> RefuseLockedAsync(
        List<(ParsedRow Row, PunchImportEmployee Employee)> accepted, List<PunchImportError> errors, CancellationToken cancellationToken)
    {
        if (accepted.Count == 0)
        {
            return accepted;
        }

        var dates = accepted.Select(a => DateOnly.FromDateTime(BusinessTime.ToLocal(a.Row.PunchTimeUtc))).ToList();
        var locked = (await periodLocks.FindLockedDatesAsync(dates.Min(), dates.Max(), cancellationToken)).ToHashSet();
        if (locked.Count == 0)
        {
            return accepted;
        }

        var open = new List<(ParsedRow Row, PunchImportEmployee Employee)>(accepted.Count);
        for (var i = 0; i < accepted.Count; i++)
        {
            if (locked.Contains(dates[i]))
            {
                errors.Add(accepted[i].Row.Error(Columns.PunchTime, PeriodErrors.Locked([dates[i]], "an imported punch").Message));
            }
            else
            {
                open.Add(accepted[i]);
            }
        }

        return open;
    }

    /// <summary>Stores the punches not already stored; returns those it stored and how many were duplicates.</summary>
    private async Task<(IReadOnlyList<PunchLog> Imported, int Duplicates)> StoreAsync(
        IReadOnlyList<(ParsedRow Row, PunchImportEmployee Employee)> accepted,
        string ipAddress,
        CancellationToken cancellationToken)
    {
        // A row repeated in the file is a duplicate of its first occurrence, like a row imported before.
        var unique = accepted
            .GroupBy(a => (a.Employee.Id, a.Row.ExternalRef))
            .Select(g => g.First())
            .ToList();
        var repeatedInFile = accepted.Count - unique.Count;

        for (var attempt = 1; ; attempt++)
        {
            var stored = await punches.FindExistingExternalRefsAsync(
                [.. unique.Select(a => (a.Employee.Id, a.Row.ExternalRef))], cancellationToken);

            var toImport = unique
                .Where(a => !stored.Contains((a.Employee.Id, a.Row.ExternalRef)))
                .Select(a => PunchLog.Import(a.Employee.Id, a.Row.PunchTimeUtc, a.Row.PunchType, a.Row.DeviceId, a.Row.ExternalRef, ipAddress))
                .ToList();

            if (toImport.Count == 0)
            {
                return ([], accepted.Count);
            }

            punches.AddRange(toImport);
            try
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return (toImport, repeatedInFile + unique.Count - toImport.Count);
            }
            catch (DuplicateKeyException) when (attempt < MaxAttempts)
            {
                unitOfWork.DiscardChanges();
                logger.LogInformation("Punch import overlapped a concurrent import; checking the stored punches again (attempt {Attempt})", attempt);
            }
        }
    }

    /// <summary>
    /// Imported punches may land on dates that were already processed, so those are processed again. A
    /// punch in the small hours can belong to the previous day's night shift (BR-12), so the range starts
    /// a day before the earliest punch.
    /// </summary>
    private Task RequestRecalculationAsync(IReadOnlyList<PunchLog> imported, CancellationToken cancellationToken)
    {
        if (imported.Count == 0)
        {
            return Task.CompletedTask;
        }

        var dates = imported.Select(p => DateOnly.FromDateTime(p.PunchTimeLocal)).ToList();
        return domainEvents.DispatchAsync(
            [new AttendanceRecalculationRequested(
                [.. imported.Select(p => p.EmployeeId).Distinct()],
                dates.Min().AddDays(-1),
                dates.Max(),
                RecalculationReason.PunchesImported)],
            cancellationToken);
    }

    private static List<PunchImportError> Parse(PunchExportRow row, DateTime nowUtc, out ParsedRow? parsed)
    {
        parsed = null;
        var errors = new List<PunchImportError>();
        PunchImportError Error(string column, string message) => new(row.RowNumber, row.EmployeeCode, column, message);

        var employeeCode = row.EmployeeCode is null ? null : OrgCodes.Normalize(row.EmployeeCode);
        if (employeeCode is null)
        {
            errors.Add(Error(Columns.EmployeeCode, "EmployeeCode is required."));
        }
        else if (employeeCode.Length > Employee.EmployeeCodeMaxLength)
        {
            errors.Add(Error(Columns.EmployeeCode, $"EmployeeCode is at most {Employee.EmployeeCodeMaxLength} characters."));
        }

        DateTime? punchTimeUtc = null;
        if (row.PunchTime is null)
        {
            errors.Add(Error(Columns.PunchTime, "PunchTime is required."));
        }
        else if (ParseTime(row.PunchTime) is not { } utc)
        {
            errors.Add(Error(Columns.PunchTime, $"'{row.PunchTime}' isn't a time such as 2026-11-27 08:58:12."));
        }
        else if (utc > nowUtc + PunchImportLimits.ClockTolerance)
        {
            errors.Add(Error(Columns.PunchTime, "The punch is in the future. Check the device clock."));
        }
        else if (DateOnly.FromDateTime(BusinessTime.ToLocal(utc)) < PunchImportLimits.EarliestDate)
        {
            errors.Add(Error(Columns.PunchTime, $"The punch is before {PunchImportLimits.EarliestDate:yyyy-MM-dd}."));
        }
        else
        {
            punchTimeUtc = utc;
        }

        PunchType? punchType = row.PunchType?.ToUpperInvariant() switch
        {
            null or "UNKNOWN" => PunchType.Unknown,
            "IN" or "I" => PunchType.In,
            "OUT" or "O" => PunchType.Out,
            _ => null,
        };
        if (punchType is null)
        {
            errors.Add(Error(Columns.PunchType, "PunchType must be In, Out, I, O or Unknown, or left blank."));
        }

        if (row.DeviceId?.Length > PunchLog.DeviceIdMaxLength)
        {
            errors.Add(Error(Columns.DeviceId, $"DeviceId is at most {PunchLog.DeviceIdMaxLength} characters."));
        }

        string? externalRef = null;
        if (row.ExternalRef is null)
        {
            errors.Add(Error(Columns.ExternalRef, "ExternalRef, the device's record ID, is required: it is what makes re-importing safe."));
        }
        else
        {
            externalRef = PunchLog.ToExternalRef(row.DeviceId, row.ExternalRef);
            if (externalRef.Length > PunchLog.ExternalRefMaxLength)
            {
                errors.Add(Error(Columns.ExternalRef, $"DeviceId and ExternalRef together are at most {PunchLog.ExternalRefMaxLength - 1} characters."));
            }
        }

        if (errors.Count == 0)
        {
            parsed = new ParsedRow(row.RowNumber, employeeCode!, punchTimeUtc!.Value, punchType!.Value, row.DeviceId, externalRef!);
        }

        return errors;
    }

    private static DateTime? ParseTime(string text)
    {
        // Wall-clock times first: "K" also matches an empty offset, and DateTimeOffset would then assume the
        // server's own time zone instead of Dhaka's.
        if (DateTime.TryParseExact(text, LocalFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return BusinessTime.ToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        }

        if (DateTimeOffset.TryParseExact(text, OffsetFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
        {
            return instant.UtcDateTime;
        }

        return null;
    }

    private sealed record ParsedRow(
        int RowNumber,
        string EmployeeCode,
        DateTime PunchTimeUtc,
        PunchType PunchType,
        string? DeviceId,
        string ExternalRef)
    {
        public PunchImportError Error(string column, string message) => new(RowNumber, EmployeeCode, column, message);
    }
}
