using Attendance.Domain.Common;

namespace Attendance.Domain.Notifications;

/// <summary>
/// An <see cref="IOutboxEvent"/> waiting to be handled (the transactional outbox, FR-11). Written in the same
/// transaction as the business change that raised the event; a background reader turns it into notifications and
/// marks it processed, in one transaction of its own.
/// </summary>
/// <remarks>
/// Not a business entity: it has no PublicId, is never exposed by the API and isn't audited. A deviation from spec
/// §3.2, which has no outbox table.
/// </remarks>
public sealed class OutboxMessage : BaseEntity
{
    public const int TypeMaxLength = 200;
    public const int LastErrorMaxLength = 1000;
    public const int CorrelationIdMaxLength = 100;

    /// <summary>Attempts before a message is given up on and left as <see cref="OutboxMessageStatus.Failed"/>.</summary>
    public const int MaxAttempts = 8;

    // For EF Core and Create.
    private OutboxMessage()
    {
    }

    /// <summary>The event's type name, e.g. <c>LeaveApplicationSubmitted</c>.</summary>
    public string Type { get; private set; } = string.Empty;

    /// <summary>The event as JSON.</summary>
    public string Payload { get; private set; } = string.Empty;

    public DateTime OccurredAtUtc { get; private set; }

    /// <summary>The correlation ID of the request that raised it, so its handling can be traced back.</summary>
    public string? CorrelationId { get; private set; }

    public OutboxMessageStatus Status { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>The reader leaves the message alone until then: a back-off after a failed attempt.</summary>
    public DateTime NextAttemptAtUtc { get; private set; }

    public DateTime? ProcessedAtUtc { get; private set; }

    public string? LastError { get; private set; }

    public static OutboxMessage Create(string type, string payload, DateTime occurredAtUtc, string? correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        RequireUtc(occurredAtUtc);

        return new OutboxMessage
        {
            Type = type.Length > TypeMaxLength ? type[..TypeMaxLength] : type,
            Payload = payload,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId is { Length: > CorrelationIdMaxLength } ? correlationId[..CorrelationIdMaxLength] : correlationId,
            Status = OutboxMessageStatus.Pending,
            NextAttemptAtUtc = occurredAtUtc,
        };
    }

    /// <summary>The message was handled; its notifications are saved in the same transaction.</summary>
    /// <exception cref="InvalidOperationException">It isn't pending.</exception>
    public void MarkProcessed(DateTime nowUtc)
    {
        EnsurePending();
        RequireUtc(nowUtc);
        Status = OutboxMessageStatus.Processed;
        Attempts++;
        ProcessedAtUtc = nowUtc;
        LastError = null;
    }

    /// <summary>
    /// An attempt failed: try again after an exponential back-off (1, 2, 4 … minutes), or give up after
    /// <see cref="MaxAttempts"/>.
    /// </summary>
    public void RecordFailure(DateTime nowUtc, string error)
    {
        EnsurePending();
        RequireUtc(nowUtc);
        Attempts++;
        LastError = error.Length > LastErrorMaxLength ? error[..LastErrorMaxLength] : error;
        if (Attempts >= MaxAttempts)
        {
            Status = OutboxMessageStatus.Failed;
            return;
        }

        NextAttemptAtUtc = nowUtc.AddMinutes(Math.Pow(2, Attempts - 1));
    }

    private void EnsurePending()
    {
        if (Status != OutboxMessageStatus.Pending)
        {
            throw new InvalidOperationException($"The outbox message is {Status}, not pending.");
        }
    }

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Times must be UTC.", nameof(value));
        }
    }
}

/// <summary>Persisted as TINYINT, so never renumber existing members. Zero is deliberately unused.</summary>
public enum OutboxMessageStatus : byte
{
    Pending = 1,
    Processed = 2,

    /// <summary>Given up after <see cref="OutboxMessage.MaxAttempts"/> failed attempts; kept for investigation.</summary>
    Failed = 3,
}
