using System.Globalization;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Processing;
using Attendance.Application.Processing.Abstractions;
using Attendance.Domain.Common;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Attendance.Infrastructure.Jobs;

/// <summary>Queues processing as a durable, retried Hangfire job.</summary>
internal sealed class HangfireAttendanceProcessingQueue(IBackgroundJobClient jobs) : IAttendanceProcessingQueue
{
    public string Enqueue(AttendanceProcessingRequest request) =>
        jobs.Enqueue<AttendanceProcessingJob>(job => job.RunAsync(
            AttendanceProcessingJob.FormatDate(request.FromDate),
            AttendanceProcessingJob.FormatDate(request.ToDate),
            request.EmployeeIds == null ? null : request.EmployeeIds.ToArray(),
            request.ProcessedBy,
            request.Reason,
            request.RunId,
            CancellationToken.None));
}

/// <summary>
/// Without Hangfire (<see cref="JobsOptions.Enabled"/> false), runs processing on the in-memory background queue:
/// not durable, so only for tests and local experiments.
/// </summary>
internal sealed class InMemoryAttendanceProcessingQueue(IBackgroundWorkQueue queue) : IAttendanceProcessingQueue
{
    public string Enqueue(AttendanceProcessingRequest request)
    {
        var command = new ProcessAttendanceCommand(request.FromDate, request.ToDate, request.EmployeeIds, request.ProcessedBy, request.RunId);
        var queued = queue.TryEnqueue(
            $"attendance-processing ({request.Reason})",
            (services, cancellationToken) => services
                .GetRequiredService<ICommandHandler<ProcessAttendanceCommand, AttendanceProcessingSummary>>()
                .HandleAsync(command, cancellationToken));

        return queued
            ? $"local-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}"
            : throw new InvalidOperationException("The background queue is full; attendance processing wasn't queued.");
    }
}

/// <summary>Schedules (or reschedules) the nightly processing job at startup, in Asia/Dhaka time.</summary>
internal sealed class NightlyProcessingRegistration(IRecurringJobManager recurringJobs, IOptions<JobsOptions> options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        recurringJobs.AddOrUpdate<AttendanceProcessingJob>(
            AttendanceProcessingJob.NightlyJobId,
            job => job.RunNightlyAsync(CancellationToken.None),
            options.Value.NightlyProcessingCron,
            new RecurringJobOptions { TimeZone = BusinessTime.Zone });
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
