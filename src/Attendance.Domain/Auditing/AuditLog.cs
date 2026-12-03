using Attendance.Domain.Common;

namespace Attendance.Domain.Auditing;

/// <summary>
/// One entry of the audit trail (FR-12, spec §3.2 AuditLogs): who did what to which record, with the values before
/// and after as JSON. Append-only (FR-12.2): the persistence layer refuses to change a saved entry and a database
/// trigger refuses every UPDATE and DELETE.
/// </summary>
/// <remarks>
/// Phase 6 writes entries for period locks and unlocks (FR-10.2). Recording every create, update and delete of
/// business entities automatically (FR-12.1) and the audit screen are Phase 7.
/// </remarks>
public sealed class AuditLog : BaseEntity, IAppendOnly
{
    public const int EntityNameMaxLength = 100;
    public const int EntityIdMaxLength = 100;
    public const int ActionMaxLength = 50;
    public const int UserIdMaxLength = 100;
    public const int UserNameMaxLength = 256;
    public const int IpAddressMaxLength = 45;
    public const int CorrelationIdMaxLength = 100;

    // For EF Core and Record.
    private AuditLog()
    {
    }

    /// <summary>The entity type, e.g. <c>AttendancePeriod</c>.</summary>
    public string EntityName { get; private set; } = string.Empty;

    /// <summary>The record's public key (PublicId, or a natural key such as <c>2026-11</c>); never an internal ID.</summary>
    public string EntityId { get; private set; } = string.Empty;

    /// <summary>What happened, e.g. <c>Lock</c> or <c>Unlock</c>.</summary>
    public string Action { get; private set; } = string.Empty;

    /// <summary>The changed values before, as JSON; null for a creation.</summary>
    public string? OldValues { get; private set; }

    /// <summary>The changed values after, as JSON.</summary>
    public string? NewValues { get; private set; }

    /// <summary>The acting user's PublicId, or <c>system</c>.</summary>
    public string UserId { get; private set; } = string.Empty;

    /// <summary>The acting user's sign-in name at the time.</summary>
    public string? UserName { get; private set; }

    public string? IpAddress { get; private set; }

    public DateTime TimestampUtc { get; private set; }

    public string? CorrelationId { get; private set; }

    public static AuditLog Record(
        string entityName,
        string entityId,
        string action,
        string? oldValues,
        string? newValues,
        string userId,
        string? userName,
        string? ipAddress,
        string? correlationId,
        DateTime timestampUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityName);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (timestampUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Times must be UTC.", nameof(timestampUtc));
        }

        return new AuditLog
        {
            EntityName = Cut(entityName, EntityNameMaxLength)!,
            EntityId = Cut(entityId, EntityIdMaxLength)!,
            Action = Cut(action, ActionMaxLength)!,
            OldValues = oldValues,
            NewValues = newValues,
            UserId = Cut(userId, UserIdMaxLength)!,
            UserName = Cut(userName, UserNameMaxLength),
            IpAddress = Cut(ipAddress, IpAddressMaxLength),
            CorrelationId = Cut(correlationId, CorrelationIdMaxLength),
            TimestampUtc = timestampUtc,
        };
    }

    private static string? Cut(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];
}
