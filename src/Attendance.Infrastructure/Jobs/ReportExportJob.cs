using System.ComponentModel;
using System.Globalization;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Reporting.Exports;
using Attendance.Domain.Reporting;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;

namespace Attendance.Infrastructure.Jobs;

/// <summary>
/// Generates a large report export in the background (FR-9.7) and notifies the requester when it is ready. Runs in
/// its own DI scope with no signed-in user; the export carries the requester's data scope from when they asked.
/// </summary>
/// <remarks>
/// Not retried: a report that failed once will fail again, and each failure notifies the requester. The export row
/// says Failed, and the exception is in the log and the Hangfire dashboard.
/// </remarks>
public sealed class ReportExportJob(ICommandHandler<RunReportExportCommand, ReportExportStatus> runExport)
{
    [AutomaticRetry(Attempts = 0)]
    [DisplayName("Report export {0}")]
    public Task RunAsync(long exportId, CancellationToken cancellationToken) =>
        runExport.HandleAsync(new RunReportExportCommand(exportId), cancellationToken);
}

internal sealed class HangfireReportExportQueue(IBackgroundJobClient jobs) : IReportExportQueue
{
    public string Enqueue(long exportId) => jobs.Enqueue<ReportExportJob>(job => job.RunAsync(exportId, CancellationToken.None));
}

/// <summary>Without Hangfire (<see cref="JobsOptions.Enabled"/> false), runs exports on the in-memory background queue: tests only.</summary>
internal sealed class InMemoryReportExportQueue(IBackgroundWorkQueue queue) : IReportExportQueue
{
    public string Enqueue(long exportId)
    {
        var queued = queue.TryEnqueue(
            "report-export",
            (services, cancellationToken) => services
                .GetRequiredService<ICommandHandler<RunReportExportCommand, ReportExportStatus>>()
                .HandleAsync(new RunReportExportCommand(exportId), cancellationToken));

        return queued
            ? $"local-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}"
            : throw new InvalidOperationException("The background queue is full; the export wasn't queued.");
    }
}
