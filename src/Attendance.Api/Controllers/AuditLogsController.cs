using Attendance.Api.Contracts.Platform;
using Attendance.Application.Auditing;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// The audit trail (FR-12): who created, changed or deleted which record, when, from where, with the values before
/// and after. Read-only here and append-only in the database. Needs <c>audit.read</c> (Admin and HRManager, FR-12.2).
/// </summary>
[Route("api/audit-logs")]
[Authorize(Policy = Permissions.Audit.Read)]
public sealed class AuditLogsController : ApiControllerBase
{
    /// <summary>Entries newest first, filtered by record, actor, action and time.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<AuditLogDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] AuditLogListRequest request,
        [FromServices] IQueryHandler<ListAuditLogsQuery, PagedResult<AuditLogDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));
}
