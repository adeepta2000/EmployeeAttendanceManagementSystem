using Attendance.Application.Notifications.Outbox;
using Attendance.Infrastructure.Email;
using FluentAssertions;
using Microsoft.Extensions.Logging;

namespace Attendance.Application.Tests.Infrastructure;

/// <summary>Notification emails never put the address, subject or body in a log line (spec §2.6: no full PII in logs).</summary>
public sealed class NotificationSenderLoggingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_log_transport_names_the_kind_and_the_user_but_not_the_employee_in_the_subject()
    {
        var logger = new CapturingLogger<LoggingNotificationSender>();
        var userId = Guid.NewGuid();
        var email = new NotificationEmail(
            userId, "LeaveSubmitted", "nusrat.jahan@nordwin.example", "Leave request from Rafiq Islam", "Rafiq Islam applied for leave.");

        await new LoggingNotificationSender(logger).SendAsync(email, Ct);

        var line = logger.Messages.Should().ContainSingle().Subject;
        line.Should().Contain("LeaveSubmitted").And.Contain(userId.ToString());
        line.Should().NotContain("Rafiq").And.NotContain("nusrat.jahan");
        email.ToString().Should().NotContain("Rafiq").And.NotContain("nusrat.jahan");
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
