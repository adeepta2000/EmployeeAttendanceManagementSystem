using System.Globalization;
using Attendance.Domain.Auditing;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Identity;
using Attendance.Domain.Notifications;
using Attendance.Domain.Periods;
using Attendance.Domain.Processing;
using Attendance.Domain.Reporting;

namespace Attendance.Infrastructure.Persistence.Auditing;

/// <summary>
/// What the automatic audit trail (FR-12.1) records and how: which entities are left out and why, which properties
/// are noise, and which values are secret or personal and must never be written in full.
/// </summary>
internal static class AuditPolicy
{
    /// <summary>Shown instead of a secret or personal value that is set; a null value stays null.</summary>
    public const string Redacted = "[redacted]";

    /// <summary>
    /// Not business entities, or recorded in full elsewhere. Everything else is audited, so a new entity is audited
    /// unless it is added here.
    /// </summary>
    private static readonly HashSet<Type> Excluded =
    [
        typeof(AuditLog),           // the trail itself
        typeof(OutboxMessage),      // delivery plumbing for notifications
        typeof(Notification),       // a message to a user about a change that is audited itself
        typeof(RefreshToken),       // session churn every 15 minutes, holding token hashes; sign-ins show on User
        typeof(PasswordResetToken), // token hashes; the password change itself shows on User
        typeof(PunchLog),           // raw punches are append-only and carry their own source, device, IP and creator (BR-10)
        typeof(AttendanceDaily),    // derived by processing from audited inputs, reproducible at will (FR-4.5)
        typeof(ProcessingRun),      // the log of a job
        typeof(ReportExport),       // the log of a job
    ];

    /// <summary>Keys and the audit columns: the entry has the record's key, the actor and the time already.</summary>
    private static readonly HashSet<string> IgnoredProperties =
        [nameof(BaseEntity.Id), nameof(IHasPublicId.PublicId), "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy"];

    /// <summary>Secrets: never written, only whether they changed. Matched anywhere in the name, ignoring case.</summary>
    private static readonly string[] SecretNameParts = ["Password", "Hash", "Token", "Secret", "SecurityStamp", "Salt"];

    /// <summary>Personal values written in part (spec §2.6: no full PII in logs).</summary>
    private static readonly HashSet<string> EmailNames = new(["Email"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> PhoneNames = new(["Phone", "Mobile", "PhoneNumber"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Personal values never written.</summary>
    private static readonly HashSet<string> PersonalNames =
        new(["DateOfBirth", "NationalId", "IpAddress", "CreatedByIp"], StringComparer.OrdinalIgnoreCase);

    /// <summary>A readable key for the few audited entities that have no PublicId and no owner to file them under.</summary>
    private static readonly Dictionary<Type, Func<object, string>> NaturalKeys = new()
    {
        // The same key the period lock's own entries use (AttendancePeriodDtos.Key).
        [typeof(AttendancePeriod)] = e =>
        {
            var period = (AttendancePeriod)e;
            return string.Create(CultureInfo.InvariantCulture, $"{period.Year:D4}-{period.Month:D2}");
        },
        [typeof(Permission)] = e => ((Permission)e).Code,
        [typeof(Domain.Settings.AppSetting)] = e => ((Domain.Settings.AppSetting)e).Key,
    };

    public static bool IsAudited(Type entityType) => !Excluded.Contains(entityType);

    public static bool IsIgnored(string propertyName) => IgnoredProperties.Contains(propertyName);

    public static string? NaturalKey(object entity) =>
        NaturalKeys.TryGetValue(entity.GetType(), out var key) ? key(entity) : null;

    /// <summary>The value as it may be written to the audit log.</summary>
    public static object? Protect(string propertyName, object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (SecretNameParts.Any(part => propertyName.Contains(part, StringComparison.OrdinalIgnoreCase))
            || PersonalNames.Contains(propertyName))
        {
            return Redacted;
        }

        if (EmailNames.Contains(propertyName) && value is string email)
        {
            return MaskEmail(email);
        }

        if (PhoneNames.Contains(propertyName) && value is string phone)
        {
            return MaskPhone(phone);
        }

        return value;
    }

    /// <summary><c>rafiq.islam@nordwin.example</c> → <c>r***@nordwin.example</c>.</summary>
    public static string MaskEmail(string email)
    {
        var at = email.LastIndexOf('@');
        return at <= 0 ? Redacted : $"{email[0]}***{email[at..]}";
    }

    /// <summary>The last two digits only: <c>***45</c>.</summary>
    public static string MaskPhone(string phone)
    {
        var digits = new string([.. phone.Where(char.IsAsciiDigit)]);
        return digits.Length <= 2 ? Redacted : $"***{digits[^2..]}";
    }
}
