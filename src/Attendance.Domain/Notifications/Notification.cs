using Attendance.Domain.Common;
using Attendance.Domain.Identity;

namespace Attendance.Domain.Notifications;

/// <summary>
/// An in-app notification for one user (FR-11.1, spec §3.2 Notifications), optionally also sent by email. The email
/// is delivered after the notification is saved, by the notification reader: <see cref="EmailStatus"/> is that
/// delivery's own small outbox, so a notification committed with a business change is emailed at least once.
/// </summary>
public sealed class Notification : BaseEntity, IHasPublicId
{
    public const int TitleMaxLength = 200;
    public const int BodyMaxLength = 1000;
    public const int LinkUrlMaxLength = 500;
    public const int EmailErrorMaxLength = 1000;

    /// <summary>Email attempts before the delivery is given up on.</summary>
    public const int MaxEmailAttempts = 6;

    // For EF Core and Create.
    private Notification()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long UserId { get; private set; }

    public User User { get; private set; } = null!;

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public NotificationType Type { get; private set; }

    /// <summary>Where the notification leads, relative to the client's origin; never an external address.</summary>
    public string? LinkUrl { get; private set; }

    public bool IsRead { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime? ReadAtUtc { get; private set; }

    public NotificationEmailStatus EmailStatus { get; private set; } = NotificationEmailStatus.NotRequested;

    public int EmailAttempts { get; private set; }

    /// <summary>When the next delivery attempt is due; null unless the email is pending.</summary>
    public DateTime? EmailNextAttemptAtUtc { get; private set; }

    public DateTime? EmailSentAtUtc { get; private set; }

    /// <summary>Why the last attempt failed or the email was skipped; never the address.</summary>
    public string? EmailError { get; private set; }

    /// <param name="sendEmail">Also email it to the user (FR-11.1: approval requests and decisions).</param>
    /// <exception cref="ArgumentException">The link isn't a path on the client's own origin.</exception>
    public static Notification Create(
        long userId, NotificationType type, string title, string body, string? linkUrl, DateTime nowUtc, bool sendEmail = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        RequireUtc(nowUtc);

        // A relative path only, so a notification can never send someone to another site.
        if (linkUrl is not null && (!linkUrl.StartsWith('/') || linkUrl.StartsWith("//", StringComparison.Ordinal)))
        {
            throw new ArgumentException("A notification link is a path on the client's own origin.", nameof(linkUrl));
        }

        return new Notification
        {
            UserId = userId,
            Type = type,
            Title = title.Length > TitleMaxLength ? title[..TitleMaxLength] : title,
            Body = body.Length > BodyMaxLength ? body[..BodyMaxLength] : body,
            LinkUrl = linkUrl,
            CreatedAtUtc = nowUtc,
            EmailStatus = sendEmail ? NotificationEmailStatus.Pending : NotificationEmailStatus.NotRequested,
            EmailNextAttemptAtUtc = sendEmail ? nowUtc : null,
        };
    }

    /// <summary>Marks the notification read; reading it again changes nothing.</summary>
    public bool MarkRead(DateTime nowUtc)
    {
        if (IsRead)
        {
            return false;
        }

        IsRead = true;
        ReadAtUtc = nowUtc;
        return true;
    }

    public void MarkEmailSent(DateTime nowUtc)
    {
        EnsureEmailPending();
        RequireUtc(nowUtc);
        EmailAttempts++;
        EmailStatus = NotificationEmailStatus.Sent;
        EmailSentAtUtc = nowUtc;
        EmailNextAttemptAtUtc = null;
        EmailError = null;
    }

    /// <summary>Nothing to send: the account is inactive or has no address. Not retried.</summary>
    public void SkipEmail(string reason)
    {
        EnsureEmailPending();
        EmailStatus = NotificationEmailStatus.Skipped;
        EmailNextAttemptAtUtc = null;
        EmailError = Cut(reason);
    }

    /// <summary>A delivery attempt failed: retry after 1, 2, 4 … minutes, or give up after <see cref="MaxEmailAttempts"/>.</summary>
    public void RecordEmailFailure(DateTime nowUtc, string error)
    {
        EnsureEmailPending();
        RequireUtc(nowUtc);
        EmailAttempts++;
        EmailError = Cut(error);
        if (EmailAttempts >= MaxEmailAttempts)
        {
            EmailStatus = NotificationEmailStatus.Failed;
            EmailNextAttemptAtUtc = null;
            return;
        }

        EmailNextAttemptAtUtc = nowUtc.AddMinutes(Math.Pow(2, EmailAttempts - 1));
    }

    private void EnsureEmailPending()
    {
        if (EmailStatus != NotificationEmailStatus.Pending)
        {
            throw new InvalidOperationException($"The notification's email is {EmailStatus}, not pending.");
        }
    }

    private static string Cut(string value) => value.Length > EmailErrorMaxLength ? value[..EmailErrorMaxLength] : value;

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Times must be UTC.", nameof(value));
        }
    }
}

/// <summary>Persisted as TINYINT, so never renumber existing members. Zero is deliberately unused.</summary>
public enum NotificationType : byte
{
    ExportReady = 1,
    ExportFailed = 2,

    /// <summary>A leave application waits for the recipient's decision (FR-11.2).</summary>
    LeaveSubmitted = 3,

    /// <summary>The recipient's leave is approved (finally, or by the manager while HR's step remains).</summary>
    LeaveApproved = 4,

    LeaveRejected = 5,

    /// <summary>A regularization request waits for the recipient's decision.</summary>
    RegularizationRaised = 6,

    /// <summary>Overtime days of the recipient's team wait for approval, as one digest.</summary>
    OvertimePendingApproval = 7,

    /// <summary>A processing run the recipient started has finished, or a whole month was processed.</summary>
    ProcessingCompleted = 8,

    ProcessingFailed = 9,
}

/// <summary>Persisted as TINYINT, so never renumber existing members. Zero is deliberately unused.</summary>
public enum NotificationEmailStatus : byte
{
    /// <summary>In-app only.</summary>
    NotRequested = 1,
    Pending = 2,
    Sent = 3,

    /// <summary>Given up after <see cref="Notification.MaxEmailAttempts"/> attempts.</summary>
    Failed = 4,

    /// <summary>Not sent: the account is inactive.</summary>
    Skipped = 5,
}
