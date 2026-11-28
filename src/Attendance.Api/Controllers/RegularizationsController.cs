using Attendance.Api.Contracts.Capture;
using Attendance.Application.Capture;
using Attendance.Application.Capture.Regularizations;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Attendance.Api.Controllers;

/// <summary>
/// Regularization requests (FR-3.5): an employee asks to correct a missed or wrong punch, and a manager or
/// HR approves or rejects it. Approval layers the requested times over the raw punches and never changes
/// them (BR-10). Raising, changing and cancelling need <c>regularization.request</c> and apply to your own
/// requests; deciding needs <c>regularization.approve</c> and never applies to your own (BR-09). Every
/// endpoint is data-scoped (FR-8.3): a request of an employee outside your scope gets 404.
/// </summary>
[Route("api/regularizations")]
public sealed class RegularizationsController : ApiControllerBase
{
    /// <summary>Lists the requests in your scope, newest attendance date first. Filter on <c>status=Pending</c> for the approvals inbox.</summary>
    [HttpGet]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PagedResult<RegularizationDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] RegularizationListRequest request,
        [FromServices] IQueryHandler<ListRegularizationsQuery, PagedResult<RegularizationDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <response code="404">No such request, or not one you can see.</response>
    [HttpGet("{publicId:guid}")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<RegularizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetRegularizationQuery, Result<RegularizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetRegularizationQuery(publicId), cancellationToken));

    /// <summary>Raises a request to correct one of your attendance dates. It is pending until someone else decides it.</summary>
    /// <response code="400">Invalid fields or times, or a date before you joined.</response>
    /// <response code="403">Your account has no active employee record.</response>
    /// <response code="409">You already have a pending request for that date: change it instead.</response>
    [HttpPost]
    [Authorize(Policy = Permissions.Regularization.Request)]
    [ProducesResponseType<RegularizationDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Raise(
        RaiseRegularizationRequest request,
        [FromServices] ICommandHandler<RaiseRegularizationCommand, Result<RegularizationDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToCommand(), cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { publicId = result.Value.PublicId }, result.Value)
            : Problem(result.Error);
    }

    /// <summary>Changes the times or reason of your own pending request. The date can't change.</summary>
    /// <response code="403">Not your request.</response>
    /// <response code="404">No such request, or not one you can see.</response>
    /// <response code="409">The request was already decided or cancelled.</response>
    [HttpPut("{publicId:guid}")]
    [Authorize(Policy = Permissions.Regularization.Request)]
    [ProducesResponseType<RegularizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Update(
        Guid publicId,
        UpdateRegularizationRequest request,
        [FromServices] ICommandHandler<UpdateRegularizationCommand, Result<RegularizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToCommand(publicId), cancellationToken));

    /// <summary>Withdraws your own pending request.</summary>
    /// <response code="403">Not your request.</response>
    /// <response code="404">No such request, or not one you can see.</response>
    /// <response code="409">The request was already decided or cancelled.</response>
    [HttpPost("{publicId:guid}/cancel")]
    [Authorize(Policy = Permissions.Regularization.Request)]
    [ProducesResponseType<RegularizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Cancel(
        Guid publicId,
        [FromServices] ICommandHandler<CancelRegularizationCommand, Result<RegularizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new CancelRegularizationCommand(publicId), cancellationToken));

    /// <summary>Approves a pending request, with an optional comment (the body may be empty). The date is queued for recalculation.</summary>
    /// <response code="403">Your own request (BR-09), or your account has no employee record.</response>
    /// <response code="404">No such request, or not one you can see.</response>
    /// <response code="409">The request was already decided or cancelled.</response>
    [HttpPost("{publicId:guid}/approve")]
    [Authorize(Policy = Permissions.Regularization.Approve)]
    [ProducesResponseType<RegularizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Approve(
        Guid publicId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RegularizationDecisionRequest? request,
        [FromServices] ICommandHandler<ApproveRegularizationCommand, Result<RegularizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new ApproveRegularizationCommand(publicId, request?.Comment), cancellationToken));

    /// <summary>Rejects a pending request; the comment saying why is required.</summary>
    /// <response code="403">Your own request (BR-09), or your account has no employee record.</response>
    /// <response code="404">No such request, or not one you can see.</response>
    /// <response code="409">The request was already decided or cancelled.</response>
    [HttpPost("{publicId:guid}/reject")]
    [Authorize(Policy = Permissions.Regularization.Approve)]
    [ProducesResponseType<RegularizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Reject(
        Guid publicId,
        RegularizationDecisionRequest request,
        [FromServices] ICommandHandler<RejectRegularizationCommand, Result<RegularizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new RejectRegularizationCommand(publicId, request.Comment ?? string.Empty), cancellationToken));
}
