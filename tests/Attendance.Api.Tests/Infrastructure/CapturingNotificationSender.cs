using System.Collections.Concurrent;
using Attendance.Application.Notifications.Outbox;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>Stands in for the notification email transport (FR-11.1): keeps every email so a test can read it.</summary>
public sealed class CapturingNotificationSender : INotificationSender
{
    private readonly ConcurrentQueue<NotificationEmail> _sent = new();

    public Task SendAsync(NotificationEmail email, CancellationToken cancellationToken)
    {
        _sent.Enqueue(email);
        return Task.CompletedTask;
    }

    public IReadOnlyList<NotificationEmail> SentTo(string address) =>
        [.. _sent.Where(m => string.Equals(m.To, address, StringComparison.OrdinalIgnoreCase))];
}
