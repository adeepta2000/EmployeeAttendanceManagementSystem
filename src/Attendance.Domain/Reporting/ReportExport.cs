using Attendance.Domain.Common;
using Attendance.Domain.Identity;

namespace Attendance.Domain.Reporting;

/// <summary>
/// A report export generated in the background because it was too large to build within the request (FR-9.7):
/// what was asked for, by whom, within which data scope, and the stored file once it is ready. The requester is
/// notified with a link to download it.
/// </summary>
/// <remarks>
/// The data scope (FR-8.3) is captured when the export is requested and stored with it, because the job runs with
/// no signed-in user: the file holds exactly what the requester could see when they asked. A log written by its
/// own job, like ProcessingRuns: no soft delete.
/// </remarks>
public sealed class ReportExport : BaseEntity, IHasPublicId
{
    public const int ParametersMaxLength = 4000;
    public const int FileNameMaxLength = 200;
    public const int FilePathMaxLength = 500;
    public const int JobIdMaxLength = 100;
    public const int FailureMaxLength = 500;

    // For EF Core and Queue.
    private ReportExport()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public ReportKind Report { get; private set; }

    public ReportFormat Format { get; private set; }

    /// <summary>The report's filters as JSON, as the requester gave them.</summary>
    public string Parameters { get; private set; } = string.Empty;

    /// <summary>
    /// The requester's employee scope when they asked, as JSON: null for the whole company, otherwise the internal
    /// employee IDs. Never leaves the server.
    /// </summary>
    public string? ScopeEmployeeIds { get; private set; }

    public long RequestedByUserId { get; private set; }

    public User RequestedByUser { get; private set; } = null!;

    public ReportExportStatus Status { get; private set; }

    public string? JobId { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>Rows in the report when it was requested.</summary>
    public int RowCount { get; private set; }

    public DateTime RequestedAtUtc { get; private set; }

    public DateTime? StartedAtUtc { get; private set; }

    public DateTime? FinishedAtUtc { get; private set; }

    /// <summary>The download's file name, e.g. <c>muster-roll-2026-11.xlsx</c>.</summary>
    public string? FileName { get; private set; }

    /// <summary>Where the file store keeps it; never sent to a client.</summary>
    public string? FilePath { get; private set; }

    public long? FileSizeBytes { get; private set; }

    /// <summary>A message safe to show the requester when the export failed; details are in the server log.</summary>
    public string? Failure { get; private set; }

    public bool IsReady => Status == ReportExportStatus.Succeeded && FilePath is not null;

    public static ReportExport Queue(
        ReportKind report,
        ReportFormat format,
        string parameters,
        string? scopeEmployeeIds,
        long requestedByUserId,
        int rowCount,
        DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parameters);
        RequireUtc(nowUtc);
        if (parameters.Length > ParametersMaxLength)
        {
            throw new ArgumentException("The report parameters are too long.", nameof(parameters));
        }

        return new ReportExport
        {
            Report = report,
            Format = format,
            Parameters = parameters,
            ScopeEmployeeIds = scopeEmployeeIds,
            RequestedByUserId = requestedByUserId,
            RowCount = rowCount,
            Status = ReportExportStatus.Queued,
            RequestedAtUtc = nowUtc,
        };
    }

    public void AssignJob(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        JobId = jobId.Length > JobIdMaxLength ? jobId[..JobIdMaxLength] : jobId;
    }

    /// <summary>The job has started (again, after a retry).</summary>
    public void Start(DateTime nowUtc)
    {
        RequireUtc(nowUtc);
        Status = ReportExportStatus.Running;
        Attempts++;
        StartedAtUtc = nowUtc;
        FinishedAtUtc = null;
        Failure = null;
    }

    public void Complete(string fileName, string filePath, long sizeBytes, int rowCount, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        RequireUtc(nowUtc);
        Status = ReportExportStatus.Succeeded;
        FileName = fileName.Length > FileNameMaxLength ? fileName[..FileNameMaxLength] : fileName;
        FilePath = filePath;
        FileSizeBytes = sizeBytes;
        RowCount = rowCount;
        FinishedAtUtc = nowUtc;
    }

    public void Fail(string failure, DateTime nowUtc)
    {
        RequireUtc(nowUtc);
        Status = ReportExportStatus.Failed;
        Failure = failure.Length > FailureMaxLength ? failure[..FailureMaxLength] : failure;
        FinishedAtUtc = nowUtc;
    }

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Times must be UTC.", nameof(value));
        }
    }
}

/// <summary>The reports of FR-9.1 to FR-9.6. Persisted as TINYINT, so never renumber existing members.</summary>
public enum ReportKind : byte
{
    DailyRegister = 1,
    MusterRoll = 2,
    OvertimeSummary = 3,
    LateEarly = 4,
    LeaveLedger = 5,
    Absenteeism = 6,
}

/// <summary>Persisted as TINYINT, so never renumber existing members.</summary>
public enum ReportFormat : byte
{
    Excel = 1,
    Pdf = 2,
}

/// <summary>Persisted as TINYINT, so never renumber existing members.</summary>
public enum ReportExportStatus : byte
{
    Queued = 1,
    Running = 2,
    Succeeded = 3,
    Failed = 4,
}
