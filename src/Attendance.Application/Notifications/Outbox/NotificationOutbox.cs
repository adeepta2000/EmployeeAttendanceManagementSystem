using System.Text.Json;
using System.Text.Json.Serialization;
using Attendance.Domain.Common;
using Attendance.Domain.Notifications;

namespace Attendance.Application.Notifications.Outbox;

/// <summary>How outbox events are written to and read from <see cref="OutboxMessage.Payload"/>.</summary>
public static class OutboxSerializer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The <see cref="OutboxMessage.Type"/> of an event: its type name.</summary>
    public static string TypeName(IOutboxEvent outboxEvent) => outboxEvent.GetType().Name;

    public static string Serialize(IOutboxEvent outboxEvent) => JsonSerializer.Serialize(outboxEvent, outboxEvent.GetType(), Json);

    /// <exception cref="JsonException">The payload isn't a <typeparamref name="TEvent"/>.</exception>
    public static TEvent Deserialize<TEvent>(string payload)
        where TEvent : IOutboxEvent =>
        JsonSerializer.Deserialize<TEvent>(payload, Json) ?? throw new JsonException($"The payload isn't a {typeof(TEvent).Name}.");
}

/// <summary>An email about a notification, ready for the transport.</summary>
/// <param name="RecipientUserId">The recipient's user PublicId, for logs (never log <paramref name="To"/>).</param>
/// <param name="Kind">The notification's type (<c>LeaveSubmitted</c>, …), for logs: the subject may name an employee.</param>
public sealed record NotificationEmail(Guid RecipientUserId, string Kind, string To, string Subject, string TextBody)
{
    // The address, and the subject and body (which may name an employee), are personal data: keep them out of
    // anything that logs the record.
    public override string ToString() => $"NotificationEmail {{ RecipientUserId = {RecipientUserId}, Kind = {Kind} }}";
}

/// <summary>
/// Delivers notification emails (FR-11.1). Infrastructure has an SMTP transport and, for development, one that only
/// logs; <c>Email:NotificationTransport</c> chooses.
/// </summary>
public interface INotificationSender
{
    /// <summary>Sends the email, or throws: the reader then retries it with a back-off.</summary>
    Task SendAsync(NotificationEmail email, CancellationToken cancellationToken);
}

/// <summary>A notification a composer wants created for one user.</summary>
/// <param name="SendEmail">Also email it: approval requests and decisions (FR-11.1).</param>
public sealed record NotificationDraft(long UserId, NotificationType Type, string Title, string Body, string? LinkUrl, bool SendEmail);

/// <summary>A pending notification email with what the reader needs to send it.</summary>
/// <param name="Notification">Tracked, so the reader can record the outcome.</param>
public sealed record PendingNotificationEmail(Notification Notification, Guid UserPublicId, string Email, bool IsActive);

/// <summary>The reader's view of the outbox and the email queue.</summary>
public interface INotificationOutboxStore
{
    /// <summary>Pending messages whose next attempt is due, oldest first. Tracked.</summary>
    Task<IReadOnlyList<OutboxMessage>> ListDueMessagesAsync(DateTime nowUtc, int take, CancellationToken cancellationToken);

    /// <summary>These messages again, after a failed save discarded the change tracker. Tracked.</summary>
    Task<IReadOnlyList<OutboxMessage>> FindMessagesAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);

    /// <summary>Notifications whose email is pending and due, oldest first, with the recipient's account. Tracked.</summary>
    Task<IReadOnlyList<PendingNotificationEmail>> ListDueEmailsAsync(DateTime nowUtc, int take, CancellationToken cancellationToken);

    void Add(Notification notification);
}

/// <summary>Turns the outbox events of one type into notifications. Reads only; the reader saves.</summary>
public interface INotificationComposer
{
    /// <summary>The <see cref="OutboxMessage.Type"/> it handles.</summary>
    string EventType { get; }

    /// <summary>The notifications for a batch of events of <see cref="EventType"/> (a batch lets a composer write digests).</summary>
    Task<IReadOnlyList<NotificationDraft>> ComposeAsync(IReadOnlyList<string> payloads, CancellationToken cancellationToken);
}

internal abstract class NotificationComposer<TEvent> : INotificationComposer
    where TEvent : IOutboxEvent
{
    public string EventType => typeof(TEvent).Name;

    public Task<IReadOnlyList<NotificationDraft>> ComposeAsync(IReadOnlyList<string> payloads, CancellationToken cancellationToken) =>
        ComposeAsync([.. payloads.Select(OutboxSerializer.Deserialize<TEvent>)], cancellationToken);

    protected abstract Task<IReadOnlyList<NotificationDraft>> ComposeAsync(IReadOnlyList<TEvent> events, CancellationToken cancellationToken);
}
