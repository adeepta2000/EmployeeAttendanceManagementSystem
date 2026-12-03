using Attendance.Application.Common.Interfaces;

namespace Attendance.Api.Services;

internal sealed class HttpRequestContext(IHttpContextAccessor httpContextAccessor) : IRequestContext
{
    public string? IpAddress => httpContextAccessor.HttpContext?.GetClientIp();

    // CorrelationIdMiddleware sets the trace identifier to the request's correlation ID.
    public string? CorrelationId => httpContextAccessor.HttpContext?.TraceIdentifier;
}
