namespace Attendance.Infrastructure.Jobs;

/// <summary>Background jobs (section <c>Jobs</c>): Hangfire, stored in the application database.</summary>
public sealed class JobsOptions
{
    public const string SectionName = "Jobs";

    public const string ValidationMessage = "Jobs:NightlyProcessingCron must be set and Jobs:WorkerCount must be 1 to 20.";

    /// <summary>
    /// False runs no Hangfire server and schedules nothing: processing requests then run on the in-memory
    /// background queue. The integration tests use that; deployments keep Hangfire on.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>When nightly processing runs, as a cron expression in Asia/Dhaka time (FR-4.4).</summary>
    public string NightlyProcessingCron { get; set; } = "0 1 * * *";

    public int WorkerCount { get; set; } = 2;

    public bool IsValid => !string.IsNullOrWhiteSpace(NightlyProcessingCron) && WorkerCount is >= 1 and <= 20;
}
