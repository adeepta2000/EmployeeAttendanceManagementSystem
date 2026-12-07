using System.Net;
using System.Net.Mail;
using System.Text;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Notifications.Outbox;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Attendance.Infrastructure.Email;

/// <summary>
/// Sends notification emails through an SMTP relay (<c>Email:NotificationTransport = Smtp</c>), with the framework's
/// </summary>
internal sealed class SmtpNotificationSender(IOptions<EmailOptions> options, ILogger<SmtpNotificationSender> logger) : INotificationSender
{
    public async Task SendAsync(NotificationEmail email, CancellationToken cancellationToken)
    {
        // Header injection: an address with a line break is refused, never sent.
        if (email.To.AsSpan().ContainsAny('\r', '\n'))
        {
            throw new ArgumentException("The recipient address contains a line break.", nameof(email));
        }

        var settings = options.Value;
        using var message = new MailMessage
        {
            From = new MailAddress(settings.From),
            Subject = email.Subject.ReplaceLineEndings(" "),
            Body = email.TextBody,
            IsBodyHtml = false,
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
        };
        message.To.Add(new MailAddress(email.To));

        using var client = new SmtpClient(settings.Smtp.Host, settings.Smtp.Port)
        {
            EnableSsl = settings.Smtp.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = settings.Smtp.TimeoutSeconds * 1000,
        };
        if (!string.IsNullOrEmpty(settings.Smtp.UserName))
        {
            client.Credentials = new NetworkCredential(settings.Smtp.UserName, settings.Smtp.Password);
        }

        await client.SendMailAsync(message, cancellationToken);
        // The subject may name an employee (full PII stays out of logs, spec §2.6), so the log names the kind only.
        logger.LogInformation("Sent {NotificationKind} notification email to user {UserId}", email.Kind, email.RecipientUserId);
    }
}

/// <summary>
/// Writes notification emails as .eml files to the pickup directory (<c>Email:NotificationTransport = Pickup</c>),
/// through the same <see cref="IEmailSender"/> as the password-reset emails, so every email of the app lands in
/// one folder (<c>App_Data/mail</c> by default). Nothing is delivered.
/// </summary>
internal sealed class PickupNotificationSender(IEmailSender emailSender, ILogger<PickupNotificationSender> logger) : INotificationSender
{
    public async Task SendAsync(NotificationEmail email, CancellationToken cancellationToken)
    {
        await emailSender.SendAsync(new EmailMessage(email.To, email.Subject, email.TextBody), cancellationToken);
        // The subject may name an employee (full PII stays out of logs, spec §2.6), so the log names the kind only.
        logger.LogInformation(
            "{NotificationKind} notification email for user {UserId} written to the pickup directory",
            email.Kind,
            email.RecipientUserId);
    }
}

/// <summary>
/// The development transport (<c>Email:NotificationTransport = Log</c>, the code default): sends nothing and logs that an
/// email would have gone out, naming the user by PublicId, never by address.
/// </summary>
internal sealed class LoggingNotificationSender(ILogger<LoggingNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(NotificationEmail email, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "{NotificationKind} notification email for user {UserId} not sent: Email:NotificationTransport is Log",
            email.Kind,
            email.RecipientUserId);
        return Task.CompletedTask;
    }
}
