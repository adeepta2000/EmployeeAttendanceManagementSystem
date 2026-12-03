namespace Attendance.Application.Common.Interfaces;

/// <summary>
/// Where the current request came from, for the audit trail (FR-12.1) and the outbox's tracing. Like
/// <see cref="ICurrentUser"/> it reads the request only, so the persistence layer can depend on it. Outside a request
/// (background jobs, seeding) both values are null.
/// </summary>
public interface IRequestContext
{
    /// <summary>The client address, after the trusted forwarded headers.</summary>
    string? IpAddress { get; }

    /// <summary>The request's correlation ID, which its log events carry too.</summary>
    string? CorrelationId { get; }
}
