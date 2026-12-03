using Attendance.Application.Auditing;

namespace Attendance.Api.Contracts.Platform;

/// <param name="EntityName">The entity type, e.g. <c>LeaveApplication</c>.</param>
/// <param name="EntityId">The record's public key (PublicId, or e.g. <c>2026-11</c> for a period).</param>
/// <param name="UserId">The actor's user PublicId, or <c>system</c>.</param>
/// <param name="Action">Create, Update, Delete, Restore, or a named action such as Lock.</param>
/// <param name="FromUtc">From this instant, inclusive.</param>
/// <param name="ToUtc">Up to this instant, inclusive.</param>
public sealed record AuditLogListRequest(
    string? EntityName, string? EntityId, string? UserId, string? Action, DateTime? FromUtc, DateTime? ToUtc, int Page = 1, int PageSize = 50)
{
    public ListAuditLogsQuery ToQuery() => new(EntityName, EntityId, UserId, Action, AsUtc(FromUtc), AsUtc(ToUtc), Page, PageSize);

    // A time without an offset is taken as UTC.
    private static DateTime? AsUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } utc => utc,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
        var unspecified => DateTime.SpecifyKind(unspecified.Value, DateTimeKind.Utc),
    };
}
