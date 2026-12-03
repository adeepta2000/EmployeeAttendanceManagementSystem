using System.Text.Json;
using System.Text.Json.Serialization;
using Attendance.Application.Common.Interfaces;
using Attendance.Domain.Auditing;

namespace Attendance.Application.Common.Auditing;

/// <summary>Where a request came from, for the audit log (FR-12.1). The API fills it from the connection.</summary>
/// <param name="IpAddress">The client address.</param>
/// <param name="CorrelationId">The request's correlation ID, which its log events carry too.</param>
public sealed record RequestOrigin(string? IpAddress, string? CorrelationId)
{
    public static RequestOrigin None { get; } = new(null, null);
}

public interface IAuditLogRepository
{
    /// <summary>Adds an entry, saved with the rest of the unit of work so the entry and the change commit together.</summary>
    void Add(AuditLog entry);

    /// <summary>The user's sign-in name, or null if there is no such user.</summary>
    Task<string?> FindUserNameAsync(long userId, CancellationToken cancellationToken);
}

/// <summary>
/// Writes audit entries (FR-12) for changes made by the signed-in caller. Call it before saving the change: the entry
/// joins the same transaction, so there is never a change without its entry or an entry without its change.
/// </summary>
internal sealed class AuditTrail(IAuditLogRepository entries, IUserContextService userContext, TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task RecordAsync(
        string entityName,
        string entityId,
        string action,
        object? oldValues,
        object? newValues,
        RequestOrigin origin,
        CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        var userName = await entries.FindUserNameAsync(current.UserId, cancellationToken);

        entries.Add(AuditLog.Record(
            entityName,
            entityId,
            action,
            oldValues is null ? null : JsonSerializer.Serialize(oldValues, Json),
            newValues is null ? null : JsonSerializer.Serialize(newValues, Json),
            current.UserPublicId.ToString(),
            userName,
            origin.IpAddress,
            origin.CorrelationId,
            timeProvider.GetUtcNow().UtcDateTime));
    }
}
