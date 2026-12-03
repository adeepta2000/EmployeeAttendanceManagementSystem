using Attendance.Domain.Common;
using Attendance.Domain.Identity;
using Attendance.Domain.Notifications;
using Attendance.Domain.Organization;

namespace Attendance.Domain.Processing;

/// <summary>
/// One manual processing run (FR-4.4, spec §4.4 "Attendance processing"): what was asked for, how far the
/// background job has got and what it did. The screen polls it for the live progress bar and the result
/// summary. Nightly runs and recalculations aren't recorded here: nobody watches them.
/// </summary>
/// <remarks>
/// A log, written only by the run's own job, so it has no soft delete (like <c>ImportBatches</c>, §3.2).
/// A retried job starts the run again from zero; processing is idempotent (FR-4.5), so that is safe.
/// </remarks>
public sealed class ProcessingRun : BaseEntity, IHasPublicId, IHasDomainEvents
{
    public const int JobIdMaxLength = 100;

    private readonly List<IDomainEvent> _domainEvents = [];

    // For EF Core and Queue.
    private ProcessingRun()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    /// <summary><see cref="ProcessingRunFinished"/> on success or failure (FR-11.2).</summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    public DateOnly FromDate { get; private set; }

    public DateOnly ToDate { get; private set; }

    public ProcessingRunScope Scope { get; private set; }

    /// <summary>Set when <see cref="Scope"/> is <see cref="ProcessingRunScope.Department"/>.</summary>
    public long? DepartmentId { get; private set; }

    public Department? Department { get; private set; }

    /// <summary>Set when the run was for exactly one chosen employee.</summary>
    public long? EmployeeId { get; private set; }

    public Employee? Employee { get; private set; }

    /// <summary>Employees asked for; null for everyone in the requester's scope when that is the whole company.</summary>
    public int? RequestedEmployeeCount { get; private set; }

    public long RequestedByUserId { get; private set; }

    public User RequestedByUser { get; private set; } = null!;

    public ProcessingRunStatus Status { get; private set; }

    /// <summary>The background job's ID, once queued.</summary>
    public string? JobId { get; private set; }

    /// <summary>How many times the job has started: more than one after a retry.</summary>
    public int Attempts { get; private set; }

    public DateTime QueuedAtUtc { get; private set; }

    public DateTime? StartedAtUtc { get; private set; }

    public DateTime? FinishedAtUtc { get; private set; }

    /// <summary>Employees the job found employed in the range; set when it starts.</summary>
    public int? TotalEmployees { get; private set; }

    /// <summary>Employee-days the job will calculate; set when it starts.</summary>
    public int? TotalDays { get; private set; }

    public int EmployeesDone { get; private set; }

    public int DaysDone { get; private set; }

    public int Created { get; private set; }

    public int Updated { get; private set; }

    public int Unchanged { get; private set; }

    public int Removed { get; private set; }

    public int Anomalies { get; private set; }

    public int Pending { get; private set; }

    /// <param name="queuedAtUtc">The server's clock, UTC.</param>
    /// <exception cref="ArgumentException">The range is empty or the time isn't UTC.</exception>
    public static ProcessingRun Queue(
        DateOnly fromDate,
        DateOnly toDate,
        ProcessingRunScope scope,
        long? departmentId,
        long? employeeId,
        int? requestedEmployeeCount,
        long requestedByUserId,
        DateTime queuedAtUtc)
    {
        if (toDate < fromDate)
        {
            throw new ArgumentException("The range ends before it starts.", nameof(toDate));
        }

        RequireUtc(queuedAtUtc);
        if ((scope == ProcessingRunScope.Department) != departmentId.HasValue)
        {
            throw new ArgumentException("A department run names its department, and only a department run does.", nameof(departmentId));
        }

        return new ProcessingRun
        {
            FromDate = fromDate,
            ToDate = toDate,
            Scope = scope,
            DepartmentId = departmentId,
            EmployeeId = employeeId,
            RequestedEmployeeCount = requestedEmployeeCount,
            RequestedByUserId = requestedByUserId,
            Status = ProcessingRunStatus.Queued,
            QueuedAtUtc = queuedAtUtc,
        };
    }

    public void AssignJob(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        JobId = jobId.Length > JobIdMaxLength ? jobId[..JobIdMaxLength] : jobId;
    }

    /// <summary>The job has started (again, after a retry): the counts restart from zero.</summary>
    public void Start(int totalEmployees, int totalDays, DateTime startedAtUtc)
    {
        RequireUtc(startedAtUtc);
        Status = ProcessingRunStatus.Running;
        Attempts++;
        StartedAtUtc = startedAtUtc;
        FinishedAtUtc = null;
        TotalEmployees = totalEmployees;
        TotalDays = totalDays;
        Record(AttendanceProcessingCounts.Empty);
    }

    /// <summary>The counts so far, after a batch of employees.</summary>
    public void Report(AttendanceProcessingCounts counts) => Record(counts);

    public void Complete(AttendanceProcessingCounts counts, DateTime finishedAtUtc)
    {
        RequireUtc(finishedAtUtc);
        Record(counts);
        Status = ProcessingRunStatus.Succeeded;
        FinishedAtUtc = finishedAtUtc;
        _domainEvents.Add(new ProcessingRunFinished(PublicId));
    }

    /// <summary>The job threw. Its retry, if any, calls <see cref="Start"/> again.</summary>
    public void Fail(DateTime failedAtUtc)
    {
        RequireUtc(failedAtUtc);
        Status = ProcessingRunStatus.Failed;
        FinishedAtUtc = failedAtUtc;
        _domainEvents.Add(new ProcessingRunFinished(PublicId));
    }

    public void ClearDomainEvents() => _domainEvents.Clear();

    private void Record(AttendanceProcessingCounts counts)
    {
        EmployeesDone = counts.Employees;
        DaysDone = counts.Days;
        Created = counts.Created;
        Updated = counts.Updated;
        Unchanged = counts.Unchanged;
        Removed = counts.Removed;
        Anomalies = counts.Anomalies;
        Pending = counts.Pending;
    }

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Times must be UTC.", nameof(value));
        }
    }
}

/// <summary>What a run covers, as the requester chose it.</summary>
public enum ProcessingRunScope : byte
{
    /// <summary>Everyone in the requester's scope: the company for HR, self and reporting tree otherwise.</summary>
    Everyone = 1,

    Department = 2,

    Employees = 3,
}

public enum ProcessingRunStatus : byte
{
    Queued = 1,
    Running = 2,
    Succeeded = 3,
    Failed = 4,
}

/// <summary>The running totals of a processing run, as the domain stores them.</summary>
public sealed record AttendanceProcessingCounts(
    int Employees, int Days, int Created, int Updated, int Unchanged, int Removed, int Anomalies, int Pending)
{
    public static AttendanceProcessingCounts Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);
}
