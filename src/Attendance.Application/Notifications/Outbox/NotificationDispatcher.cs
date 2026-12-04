using System.Text;
using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Identity;
using Attendance.Application.Settings;
using Attendance.Domain.Notifications;
using Attendance.Domain.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Attendance.Application.Notifications.Outbox;

/// <param name="Messages">Outbox messages handled (turned into notifications).</param>
/// <param name="Failed">Outbox messages whose attempt failed; they are retried later.</param>
/// <param name="EmailsSent">Notification emails delivered.</param>
public sealed record NotificationDispatchSummary(int Messages, int Failed, int EmailsSent);

/// <summary>
/// The reading half of the transactional outbox (FR-11): turns committed <see cref="OutboxMessage"/>s into in-app
/// notifications, then delivers the pending notification emails. A Hangfire job runs it every minute and after each
/// save that wrote messages.
/// </summary>
/// <remarks>
/// <para>Each batch of messages of one type is handled in one transaction: its notifications are inserted and the
/// messages marked processed together, so a notification is created exactly once. <see cref="OutboxMessage.Status"/>
/// is a concurrency token, so a second reader that took the same messages loses its whole save.</para>
/// <para>Emails go out after their notification is saved, at least once: a crash between sending and saving resends
/// one. A failed attempt backs off and is retried (<see cref="Notification.MaxEmailAttempts"/>).</para>
/// </remarks>
public sealed class NotificationDispatcher(
    INotificationOutboxStore store,
    IEnumerable<INotificationComposer> composers,
    INotificationSender sender,
    ISystemSettingsReader settings,
    IUnitOfWork unitOfWork,
    IOptions<AuthOptions> authOptions,
    TimeProvider timeProvider,
    ILogger<NotificationDispatcher> logger)
{
    public const int MessageBatchSize = 200;
    public const int EmailBatchSize = 100;

    // A pass never runs away: at most this many batches, then the next run carries on.
    private const int MaxBatchesPerRun = 50;

    private readonly Dictionary<string, INotificationComposer> _composers = composers.ToDictionary(c => c.EventType, StringComparer.Ordinal);

    public async Task<NotificationDispatchSummary> DispatchAsync(CancellationToken cancellationToken)
    {
        var (handled, failed) = await HandleMessagesAsync(cancellationToken);
        var sent = await SendEmailsAsync(cancellationToken);
        if (handled + failed + sent > 0)
        {
            logger.LogInformation(
                "Notification outbox: {Handled} messages handled, {Failed} failed, {Sent} emails sent", handled, failed, sent);
        }

        return new NotificationDispatchSummary(handled, failed, sent);
    }

    private async Task<(int Handled, int Failed)> HandleMessagesAsync(CancellationToken cancellationToken)
    {
        var handled = 0;
        var failed = 0;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var due = await store.ListDueMessagesAsync(Now(), MessageBatchSize, cancellationToken);
            if (due.Count == 0)
            {
                break;
            }

            // In the order they were written; a failure discards the change tracker, so reload before the next group.
            var discarded = false;
            foreach (var group in due.GroupBy(m => m.Type).OrderBy(g => g.Min(m => m.Id)))
            {
                var outcome = await HandleGroupAsync([.. group], cancellationToken);
                handled += outcome.Handled;
                failed += outcome.Failed;
                if (outcome.Discarded)
                {
                    discarded = true;
                    break;
                }
            }

            // A short batch handled in full was the last; after a discard, reload what is still pending.
            if (due.Count < MessageBatchSize && !discarded)
            {
                break;
            }
        }

        return (handled, failed);
    }

    private async Task<(int Handled, int Failed, bool Discarded)> HandleGroupAsync(
        IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken)
    {
        var type = messages[0].Type;
        try
        {
            if (!_composers.TryGetValue(type, out var composer))
            {
                throw new InvalidOperationException($"No notification composer handles outbox events of type '{type}'.");
            }

            var drafts = await composer.ComposeAsync([.. messages.Select(m => m.Payload)], cancellationToken);
            var now = Now();
            foreach (var draft in drafts)
            {
                // The toggles of System Settings (screen 36) are read when the message is handled, not when it was written.
                if (!await IsWantedAsync(draft.Type, cancellationToken))
                {
                    continue;
                }

                var email = draft.SendEmail && await IsEmailWantedAsync(draft.Type, cancellationToken);
                store.Add(Notification.Create(draft.UserId, draft.Type, draft.Title, draft.Body, draft.LinkUrl, now, email));
            }

            foreach (var message in messages)
            {
                message.MarkProcessed(now);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return (messages.Count, 0, false);
        }
        catch (ConcurrencyConflictException)
        {
            // Another reader handled them first; its notifications stand.
            unitOfWork.DiscardChanges();
            return (0, 0, true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Handling {Count} outbox messages of type {Type} failed; they will be retried", messages.Count, type);
            unitOfWork.DiscardChanges();
            await RecordFailureAsync([.. messages.Select(m => m.Id)], exception, cancellationToken);
            return (0, messages.Count, true);
        }
    }

    private async Task<bool> IsWantedAsync(NotificationType type, CancellationToken cancellationToken) =>
        type is not (NotificationType.ProcessingCompleted or NotificationType.ProcessingFailed)
        || await settings.GetBoolAsync(SystemSettings.Keys.ProcessingNotices, cancellationToken);

    private async Task<bool> IsEmailWantedAsync(NotificationType type, CancellationToken cancellationToken) => type switch
    {
        NotificationType.LeaveSubmitted or NotificationType.LeaveApproved or NotificationType.LeaveRejected =>
            await settings.GetBoolAsync(SystemSettings.Keys.EmailLeave, cancellationToken),
        NotificationType.RegularizationRaised => await settings.GetBoolAsync(SystemSettings.Keys.EmailRegularization, cancellationToken),
        NotificationType.OvertimePendingApproval => await settings.GetBoolAsync(SystemSettings.Keys.EmailOvertime, cancellationToken),
        _ => true,
    };

    private async Task RecordFailureAsync(IReadOnlyCollection<long> ids, Exception exception, CancellationToken cancellationToken)
    {
        try
        {
            var now = Now();
            foreach (var message in await store.FindMessagesAsync(ids, cancellationToken))
            {
                if (message.Status == OutboxMessageStatus.Pending)
                {
                    message.RecordFailure(now, $"{exception.GetType().Name}: {exception.Message}");
                }
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            unitOfWork.DiscardChanges();
        }
    }

    private async Task<int> SendEmailsAsync(CancellationToken cancellationToken)
    {
        var sent = 0;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var due = await store.ListDueEmailsAsync(Now(), EmailBatchSize, cancellationToken);
            foreach (var email in due)
            {
                if (!await DeliverAsync(email, cancellationToken))
                {
                    // The change tracker was discarded: the rest of this batch is no longer tracked.
                    return sent;
                }

                sent += email.Notification.EmailStatus == NotificationEmailStatus.Sent ? 1 : 0;
            }

            if (due.Count < EmailBatchSize)
            {
                break;
            }
        }

        return sent;
    }

    /// <returns>False when saving the outcome lost a race and the change tracker was discarded.</returns>
    private async Task<bool> DeliverAsync(PendingNotificationEmail email, CancellationToken cancellationToken)
    {
        var notification = email.Notification;
        if (!email.IsActive)
        {
            notification.SkipEmail("The account is inactive.");
        }
        else
        {
            try
            {
                await sender.SendAsync(ToEmail(email), cancellationToken);
                notification.MarkEmailSent(Now());
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(
                    exception, "Emailing notification {NotificationId} to user {UserId} failed", notification.PublicId, email.UserPublicId);
                notification.RecordEmailFailure(Now(), exception.GetType().Name);
            }
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (ConcurrencyConflictException)
        {
            unitOfWork.DiscardChanges();
            return false;
        }
    }

    private NotificationEmail ToEmail(PendingNotificationEmail email)
    {
        var notification = email.Notification;
        var body = new StringBuilder()
            .AppendLine(notification.Title)
            .AppendLine()
            .AppendLine(notification.Body);
        if (notification.LinkUrl is not null)
        {
            body.AppendLine().Append("Open it in Nordwin Attendance: ")
                .Append(authOptions.Value.ClientBaseUrl.TrimEnd('/'))
                .AppendLine(notification.LinkUrl);
        }

        body.AppendLine().AppendLine("You can see all your notifications in Nordwin Attendance.");
        return new NotificationEmail(email.UserPublicId, notification.Type.ToString(), email.Email, notification.Title, body.ToString());
    }

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;
}
