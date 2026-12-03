using System.ComponentModel;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Notifications.Outbox;
using Attendance.Infrastructure.Persistence.Interceptors;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Attendance.Infrastructure.Jobs;

/// <summary>
/// The Hangfire reader of the notification outbox (FR-11): every minute, and soon after each save that wrote outbox
/// messages. One run at a time across every server (<see cref="DisableConcurrentExecutionAttribute"/>), so an email
/// isn't sent twice by two readers.
/// </summary>
/// <remarks>
/// Not retried by Hangfire: the reader retries failed messages and emails itself, with a back-off, and the next run is
/// at most a minute away.
/// </remarks>
public sealed class NotificationOutboxJob(NotificationDispatcher dispatcher)
{
    public const string RecurringJobId = "notification-outbox";

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 30)]
    [DisplayName("Notification outbox")]
    public Task RunAsync(CancellationToken cancellationToken) => dispatcher.DispatchAsync(cancellationToken);
}

/// <summary>
/// Queues a reader run after a save wrote outbox messages, at most one every few seconds: a run reads everything that
/// is due, so a burst of saves (a processing run's batches) needs one run, and the minute schedule catches the rest.
/// </summary>
/// <remarks>
/// The job client is resolved on first use, not injected: every DbContext builds the outbox interceptor and with it this
/// signal, including the startup guard's context that creates the database, and Hangfire's SQL Server storage connects
/// to the database as soon as it is built, so an injected client failed the start on a database that didn't exist yet.
/// </remarks>
internal sealed class HangfireOutboxSignal(IServiceProvider services, TimeProvider timeProvider, ILogger<HangfireOutboxSignal> logger) : IOutboxSignal
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);
    private long _lastQueuedTicks;

    public void MessagesWritten()
    {
        var now = timeProvider.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _lastQueuedTicks);
        if (now - last < Quiet.Ticks || Interlocked.CompareExchange(ref _lastQueuedTicks, now, last) != last)
        {
            return;
        }

        try
        {
            services.GetRequiredService<IBackgroundJobClient>().Enqueue<NotificationOutboxJob>(job => job.RunAsync(CancellationToken.None));
        }
        catch (Exception exception)
        {
            // The change is saved and its messages with it; the scheduled run delivers them.
            logger.LogWarning(exception, "Could not queue the notification outbox reader; the scheduled run will pick the messages up");
        }
    }
}

/// <summary>Without Hangfire (<see cref="JobsOptions.Enabled"/> false), runs the reader on the in-memory background queue: tests only.</summary>
internal sealed class InMemoryOutboxSignal(IBackgroundWorkQueue queue) : IOutboxSignal
{
    public void MessagesWritten() =>
        queue.TryEnqueue(
            "notification-outbox",
            (services, cancellationToken) => services.GetRequiredService<NotificationDispatcher>().DispatchAsync(cancellationToken));
}

/// <summary>Schedules the outbox reader every minute at startup.</summary>
internal sealed class NotificationOutboxRegistration(IRecurringJobManager recurringJobs) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        recurringJobs.AddOrUpdate<NotificationOutboxJob>(
            NotificationOutboxJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            Cron.Minutely());
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
