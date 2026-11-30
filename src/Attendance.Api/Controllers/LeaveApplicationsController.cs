using Attendance.Api.Contracts.Leave;
using Attendance.Application.Common.Files;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Leave;
using Attendance.Application.Leave.Applications;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Attendance.Api.Controllers;

/// <summary>
/// Leave applications (FR-6.3 to FR-6.7). Applying needs <c>leave.apply</c> and is always for yourself. Deciding
/// needs <c>leave.approve</c>, never for your own application (BR-09): the reporting manager first, then HR (with
/// company-wide scope) for leave types that ask for it. Reading is data-scoped (FR-8.3): an application of an
/// employee outside your scope gets 404.
/// </summary>
[Route("api/leave-applications")]
public sealed class LeaveApplicationsController : ApiControllerBase
{
    private const long SubmitRequestLimit = LeaveAttachmentRules.MaxBytes + 64 * 1024;

    /// <summary>Lists the applications in your scope, newest first day first.</summary>
    [HttpGet]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PagedResult<LeaveApplicationDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] LeaveApplicationListRequest request,
        [FromServices] IQueryHandler<ListLeaveApplicationsQuery, PagedResult<LeaveApplicationDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <response code="404">No such application, or not one you can see.</response>
    [HttpGet("{publicId:guid}")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<LeaveApplicationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetLeaveApplicationQuery, Result<LeaveApplicationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetLeaveApplicationQuery(publicId), cancellationToken));

    /// <summary>Downloads the application's supporting document.</summary>
    /// <response code="404">No such application, not one you can see, or no attachment.</response>
    [HttpGet("{publicId:guid}/attachment")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Attachment(
        Guid publicId,
        [FromServices] IQueryHandler<GetLeaveAttachmentQuery, Result<LeaveAttachment>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new GetLeaveAttachmentQuery(publicId), cancellationToken);
        return result.IsSuccess
            ? File(result.Value.Content, result.Value.ContentType, result.Value.FileName)
            : Problem(result.Error);
    }

    /// <summary>
    /// What an application would take before you submit it: working days counted, weekly offs and holidays
    /// excluded, the balance after approval, and every reason the submit would be refused. Saves nothing.
    /// </summary>
    /// <response code="403">Your account has no active employee record.</response>
    [HttpPost("preview")]
    [Authorize(Policy = Permissions.Leave.Apply)]
    [ProducesResponseType<LeavePreviewDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> Preview(
        PreviewLeaveApplicationRequest request,
        [FromServices] IQueryHandler<PreviewLeaveApplicationQuery, Result<LeavePreviewDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <summary>
    /// Applies for leave for yourself, as multipart/form-data with an optional <c>attachment</c>. Its days are
    /// reserved on your balance at once (BR-13) and it waits for your reporting manager.
    /// </summary>
    /// <response code="400">Invalid fields or attachment, not enough balance, no working day, too little notice, or the leave type's policy.</response>
    /// <response code="403">Your account has no active employee record.</response>
    /// <response code="409">It overlaps an application of yours, or falls in a locked month (BR-08).</response>
    [HttpPost]
    [Authorize(Policy = Permissions.Leave.Apply)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(SubmitRequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = SubmitRequestLimit)]
    [ProducesResponseType<LeaveApplicationDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Submit(
        [FromForm] SubmitLeaveApplicationForm form,
        [FromServices] ICommandHandler<SubmitLeaveApplicationCommand, Result<LeaveApplicationDto>> handler,
        CancellationToken cancellationToken)
    {
        await using var content = form.Attachment?.OpenReadStream();
        var attachment = form.Attachment is { } file
            ? new UploadedFile(file.FileName, file.ContentType, file.Length, content!)
            : null;
        var command = new SubmitLeaveApplicationCommand(
            form.LeaveTypeId, form.FromDate, form.ToDate, form.IsHalfDayStart, form.IsHalfDayEnd, form.Reason ?? string.Empty, attachment);

        var result = await handler.HandleAsync(command, cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { publicId = result.Value.PublicId }, result.Value)
            : Problem(result.Error);
    }

    /// <summary>
    /// Approves the level the application waits for, with an optional comment (the body may be empty). At the
    /// last level its days are taken and its dates are recalculated as OnLeave (FR-6.6).
    /// </summary>
    /// <response code="403">Your own application (BR-09), the HR level without company scope, or the HR level after you approved as manager.</response>
    /// <response code="404">No such application, or not one you can see.</response>
    /// <response code="409">Already decided or cancelled, or in a locked month.</response>
    [HttpPost("{publicId:guid}/approve")]
    [Authorize(Policy = Permissions.Leave.Approve)]
    [ProducesResponseType<LeaveApplicationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Approve(
        Guid publicId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LeaveDecisionRequest? request,
        [FromServices] ICommandHandler<ApproveLeaveApplicationCommand, Result<LeaveApplicationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new ApproveLeaveApplicationCommand(publicId, request?.Comment), cancellationToken));

    /// <summary>Rejects the application; the comment saying why is required. Its reserved days are given back.</summary>
    /// <response code="403">Your own application (BR-09), or the HR level without company scope.</response>
    /// <response code="404">No such application, or not one you can see.</response>
    /// <response code="409">Already decided or cancelled.</response>
    [HttpPost("{publicId:guid}/reject")]
    [Authorize(Policy = Permissions.Leave.Approve)]
    [ProducesResponseType<LeaveApplicationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Reject(
        Guid publicId,
        LeaveDecisionRequest request,
        [FromServices] ICommandHandler<RejectLeaveApplicationCommand, Result<LeaveApplicationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new RejectLeaveApplicationCommand(publicId, request.Comment ?? string.Empty), cancellationToken));

    /// <summary>
    /// Cancels a pending or approved application: your own, or, with <c>leave.approve</c>, one of an employee in
    /// your scope. The days go back to the balance; cancelling approved leave needs a reason and recalculates its
    /// dates (FR-6.7). The body may be empty for a pending application.
    /// </summary>
    /// <response code="400">Approved leave and no reason.</response>
    /// <response code="403">Not your application, and you can't approve leave.</response>
    /// <response code="404">No such application, or not one you can see.</response>
    /// <response code="409">Already rejected or cancelled, or approved leave in a locked month.</response>
    [HttpPost("{publicId:guid}/cancel")]
    [ProducesResponseType<LeaveApplicationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Cancel(
        Guid publicId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelLeaveApplicationRequest? request,
        [FromServices] ICommandHandler<CancelLeaveApplicationCommand, Result<LeaveApplicationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new CancelLeaveApplicationCommand(publicId, request?.Reason), cancellationToken));
}
