using Attendance.Api.Contracts.Reporting;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Notifications;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Your in-app notifications (FR-11.1): approval requests and decisions, overtime waiting for you, processing runs and
/// report exports. Only ever your own.
/// </summary>
[Route("api/notifications")]
public sealed class NotificationsController : ApiControllerBase
{
    /// <summary>Newest first, with the unread count.</summary>
    [HttpGet]
    [ProducesResponseType<NotificationListDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> List(
        [FromQuery] NotificationListRequest request,
        [FromServices] IQueryHandler<ListMyNotificationsQuery, NotificationListDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListMyNotificationsQuery(request.UnreadOnly, request.Page, request.PageSize), cancellationToken));

    /// <summary>How many are unread (the bell's badge).</summary>
    [HttpGet("unread-count")]
    [ProducesResponseType<UnreadNotificationCountDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> UnreadCount(
        [FromServices] IQueryHandler<CountMyUnreadNotificationsQuery, UnreadNotificationCountDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new CountMyUnreadNotificationsQuery(), cancellationToken));

    /// <summary>Marks all of them read.</summary>
    [HttpPost("read-all")]
    [ProducesResponseType<UnreadNotificationCountDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> MarkAllRead(
        [FromServices] ICommandHandler<MarkAllNotificationsReadCommand, UnreadNotificationCountDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new MarkAllNotificationsReadCommand(), cancellationToken));

    /// <response code="404">No such notification, or someone else's.</response>
    [HttpPost("{publicId:guid}/read")]
    [ProducesResponseType<NotificationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> MarkRead(
        Guid publicId,
        [FromServices] ICommandHandler<MarkNotificationReadCommand, Result<NotificationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new MarkNotificationReadCommand(publicId), cancellationToken));
}
