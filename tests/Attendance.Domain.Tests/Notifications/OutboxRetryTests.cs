using Attendance.Domain.Notifications;
using FluentAssertions;

namespace Attendance.Domain.Tests.Notifications;

/// <summary>The outbox's and the email queue's retry rules (FR-11): exponential back-off, then give up and keep the row.</summary>
public sealed class OutboxRetryTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 6, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_new_message_is_due_at_once_and_processing_it_ends_the_retries()
    {
        var message = OutboxMessage.Create("LeaveApplicationSubmitted", "{}", Now, "corr-1");

        (message.Status, message.NextAttemptAtUtc, message.Attempts).Should().Be((OutboxMessageStatus.Pending, Now, 0));

        message.MarkProcessed(Now.AddSeconds(5));
        (message.Status, message.ProcessedAtUtc).Should().Be((OutboxMessageStatus.Processed, Now.AddSeconds(5)));
        FluentActions.Invoking(() => message.RecordFailure(Now, "late")).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void A_failing_message_backs_off_1_2_4_minutes_and_fails_for_good_after_the_last_attempt()
    {
        var message = OutboxMessage.Create("LeaveApplicationSubmitted", "{}", Now, null);

        message.RecordFailure(Now, "boom");
        message.NextAttemptAtUtc.Should().Be(Now.AddMinutes(1));
        message.RecordFailure(Now, "boom");
        message.NextAttemptAtUtc.Should().Be(Now.AddMinutes(2));
        message.RecordFailure(Now, "boom");
        message.NextAttemptAtUtc.Should().Be(Now.AddMinutes(4));

        for (var attempt = 4; attempt <= OutboxMessage.MaxAttempts; attempt++)
        {
            message.RecordFailure(Now, new string('x', 5000));
        }

        message.Status.Should().Be(OutboxMessageStatus.Failed);
        message.Attempts.Should().Be(OutboxMessage.MaxAttempts);
        message.LastError!.Length.Should().BeLessThanOrEqualTo(1000);
    }

    [Fact]
    public void Only_a_notification_that_asks_for_an_email_queues_one()
    {
        Notification.Create(1, NotificationType.LeaveApproved, "Approved", "Body", "/leave/me", Now)
            .EmailStatus.Should().Be(NotificationEmailStatus.NotRequested);

        var emailed = Notification.Create(1, NotificationType.LeaveApproved, "Approved", "Body", "/leave/me", Now, sendEmail: true);
        (emailed.EmailStatus, emailed.EmailNextAttemptAtUtc).Should().Be((NotificationEmailStatus.Pending, Now));

        emailed.MarkEmailSent(Now.AddMinutes(1));
        (emailed.EmailStatus, emailed.EmailSentAtUtc, emailed.EmailNextAttemptAtUtc).Should().Be((NotificationEmailStatus.Sent, Now.AddMinutes(1), null));
    }

    [Fact]
    public void A_failing_email_backs_off_and_gives_up_after_its_attempts()
    {
        var notification = Notification.Create(1, NotificationType.LeaveSubmitted, "Request", "Body", null, Now, sendEmail: true);

        notification.RecordEmailFailure(Now, "relay down");
        notification.EmailNextAttemptAtUtc.Should().Be(Now.AddMinutes(1));
        for (var attempt = 2; attempt <= Notification.MaxEmailAttempts; attempt++)
        {
            notification.RecordEmailFailure(Now, "relay down");
        }

        (notification.EmailStatus, notification.EmailNextAttemptAtUtc).Should().Be((NotificationEmailStatus.Failed, null));
    }

    [Theory]
    [InlineData("https://evil.example/leave")]
    [InlineData("//evil.example/leave")]
    [InlineData("leave/me")]
    public void A_link_must_stay_on_the_clients_own_origin(string link) =>
        FluentActions.Invoking(() => Notification.Create(1, NotificationType.LeaveApproved, "Approved", "Body", link, Now))
            .Should().Throw<ArgumentException>();
}
