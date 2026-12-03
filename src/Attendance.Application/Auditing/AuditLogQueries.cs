using System.Text.Json;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Auditing;
using Attendance.Shared.Paging;
using FluentValidation;

namespace Attendance.Application.Auditing;

/// <summary>Filters of the audit log; every one optional.</summary>
/// <param name="UserId">The actor's user PublicId, or <c>system</c>.</param>
public sealed record AuditLogFilter(
    string? EntityName, string? EntityId, string? UserId, string? Action, DateTime? FromUtc, DateTime? ToUtc);

public interface IAuditLogReader
{
    /// <summary>Entries matching the filter, newest first. Not tracked.</summary>
    Task<PagedResult<AuditLog>> ListAsync(AuditLogFilter filter, int page, int pageSize, CancellationToken cancellationToken);
}

/// <param name="OldValues">The changed values before, as a JSON object; null for a creation.</param>
/// <param name="NewValues">The changed values after; null for a hard delete.</param>
public sealed record AuditLogDto(
    string EntityName,
    string EntityId,
    string Action,
    JsonElement? OldValues,
    JsonElement? NewValues,
    string UserId,
    string? UserName,
    string? IpAddress,
    DateTime TimestampUtc,
    string? CorrelationId);

/// <summary>
/// The audit log (FR-12.2), newest first. Needs <c>audit.read</c>, which only the Admin and HRManager bundles hold;
/// the trail is company-wide, so there is no data scoping beyond that permission.
/// </summary>
public sealed record ListAuditLogsQuery(
    string? EntityName = null,
    string? EntityId = null,
    string? UserId = null,
    string? Action = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int Page = 1,
    int PageSize = 50) : IQuery<PagedResult<AuditLogDto>>
{
    public const int MaxPageSize = 200;
}

internal sealed class ListAuditLogsQueryValidator : AbstractValidator<ListAuditLogsQuery>
{
    public ListAuditLogsQueryValidator()
    {
        RuleFor(q => q.EntityName).MaximumLength(AuditLog.EntityNameMaxLength);
        RuleFor(q => q.EntityId).MaximumLength(AuditLog.EntityIdMaxLength);
        RuleFor(q => q.UserId).MaximumLength(AuditLog.UserIdMaxLength);
        RuleFor(q => q.Action).MaximumLength(AuditLog.ActionMaxLength);
        RuleFor(q => q.ToUtc)
            .GreaterThanOrEqualTo(q => q.FromUtc)
            .When(q => q.FromUtc is not null && q.ToUtc is not null)
            .WithMessage("The end must not be before the start.");
        RuleFor(q => q.Page).InclusiveBetween(1, 10_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListAuditLogsQuery.MaxPageSize);
    }
}

internal sealed class ListAuditLogsQueryHandler(IAuditLogReader reader) : IQueryHandler<ListAuditLogsQuery, PagedResult<AuditLogDto>>
{
    public async Task<PagedResult<AuditLogDto>> HandleAsync(ListAuditLogsQuery query, CancellationToken cancellationToken)
    {
        var filter = new AuditLogFilter(
            Blank(query.EntityName), Blank(query.EntityId), Blank(query.UserId), Blank(query.Action), query.FromUtc, query.ToUtc);
        var page = await reader.ListAsync(filter, query.Page, query.PageSize, cancellationToken);
        return page.Map(ToDto);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AuditLogDto ToDto(AuditLog entry) => new(
        entry.EntityName,
        entry.EntityId,
        entry.Action,
        Parse(entry.OldValues),
        Parse(entry.NewValues),
        entry.UserId,
        entry.UserName,
        entry.IpAddress,
        entry.TimestampUtc,
        entry.CorrelationId);

    private static JsonElement? Parse(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
