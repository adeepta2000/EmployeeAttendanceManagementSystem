using System.ComponentModel;
using System.Globalization;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Processing;
using Attendance.Domain.Common;
using Attendance.Domain.Processing;
using Hangfire;

namespace Attendance.Infrastructure.Jobs;

/// <summary>
/// The Hangfire jobs of attendance processing (FR-4.4). Each runs in its own DI scope with no signed-in user,
/// so the audit actor is <c>system</c>; <c>ProcessedBy</c> still records who asked for a manual run.
/// </summary>
/// <remarks>
/// Arguments are stored as JSON in the job, so dates travel as <c>yyyy-MM-dd</c> strings and employee IDs as an
/// array. Processing is idempotent (FR-4.5), so a retried or repeated job is harmless.
/// </remarks>
public sealed class AttendanceProcessingJob(
    ICommandHandler<ProcessAttendanceCommand, AttendanceProcessingSummary> processAttendance,
    TimeProvider timeProvider)
{
    public const string NightlyJobId = "attendance-nightly";

    internal const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Processes a date range for some employees, or for everyone when <paramref name="employeeIds"/> is null.
    /// A manual run reports its progress to the <c>ProcessingRun</c> with internal ID <paramref name="runId"/>.
    /// </summary>
    [AutomaticRetry(Attempts = 3)]
    [DisplayName("Process attendance {0} to {1} ({4})")]
    public Task RunAsync(
        string fromDate, string toDate, long[]? employeeIds, string processedBy, string reason, long? runId, CancellationToken cancellationToken) =>
        processAttendance.HandleAsync(
            new ProcessAttendanceCommand(ParseDate(fromDate), ParseDate(toDate), employeeIds, processedBy, runId),
            cancellationToken);

    /// <summary>
    /// Processes yesterday for every employee, and the day before again: a night shift whose punch window was
    /// still open at the last run (Pending) is closed by now, since no window reaches further than the next day.
    /// </summary>
    [AutomaticRetry(Attempts = 3)]
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60)]
    [DisplayName("Nightly attendance processing")]
    public Task RunNightlyAsync(CancellationToken cancellationToken)
    {
        var today = BusinessTime.Today(timeProvider.GetUtcNow().UtcDateTime);
        return processAttendance.HandleAsync(
            new ProcessAttendanceCommand(today.AddDays(-2), today.AddDays(-1), EmployeeIds: null, AttendanceDaily.SystemActor),
            cancellationToken);
    }

    internal static string FormatDate(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static DateOnly ParseDate(string value) => DateOnly.ParseExact(value, DateFormat, CultureInfo.InvariantCulture);
}
