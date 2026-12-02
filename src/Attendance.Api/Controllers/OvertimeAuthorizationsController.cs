using Attendance.Api.Contracts.Overtime;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Overtime;
using Attendance.Application.Overtime.Authorizations;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// OT authorizations (FR-5.5, screen 17): a manager authorizes OT for an employee before the day. Where the
/// employee's OT rule is in pre-approved mode, only authorized minutes count. Raising, changing and cancelling need
/// <c>overtime.authorize</c> and never apply to your own OT (BR-09). Every endpoint is data-scoped (FR-8.3).
/// </summary>
[Route("api/overtime-authorizations")]
public sealed class OvertimeAuthorizationsController : ApiControllerBase
{
    /// <summary>Lists the authorizations in your scope, newest date first.</summary>
    [HttpGet]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PagedResult<OvertimeAuthorizationDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] OvertimeAuthorizationListRequest request,
        [FromServices] IQueryHandler<ListOvertimeAuthorizationsQuery, PagedResult<OvertimeAuthorizationDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <response code="404">No such authorization, or not one you can see.</response>
    [HttpGet("{publicId:guid}")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<OvertimeAuthorizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetOvertimeAuthorizationQuery, Result<OvertimeAuthorizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetOvertimeAuthorizationQuery(publicId), cancellationToken));

    /// <summary>Authorizes OT for an employee on a date, today or later. It is in force at once.</summary>
    /// <response code="400">Invalid fields, a past date, a date before joining, or an employee who isn't active or in your scope.</response>
    /// <response code="403">The employee is you (BR-09), or your account has no employee record.</response>
    /// <response code="409">OT is already authorized for that employee and date: change that one instead.</response>
    [HttpPost]
    [Authorize(Policy = Permissions.Overtime.Authorize)]
    [ProducesResponseType<OvertimeAuthorizationDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Raise(
        RaiseOvertimeAuthorizationRequest request,
        [FromServices] ICommandHandler<RaiseOvertimeAuthorizationCommand, Result<OvertimeAuthorizationDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToCommand(), cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { publicId = result.Value.PublicId }, result.Value)
            : Problem(result.Error);
    }

    /// <summary>
    /// Authorizes the same OT (date, minutes, reason) for up to 100 employees at once (screen 17), all or nothing:
    /// the first employee who fails a check refuses the request and the problem names them.
    /// </summary>
    /// <response code="400">Invalid fields, a past date, a date before someone joined, or an employee who isn't active or in your scope.</response>
    /// <response code="403">You are among the employees (BR-09), or your account has no employee record.</response>
    /// <response code="409">OT is already authorized on that date for some of them; the problem names who.</response>
    [HttpPost("bulk")]
    [Authorize(Policy = Permissions.Overtime.Authorize)]
    [ProducesResponseType<IReadOnlyList<OvertimeAuthorizationDto>>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RaiseMany(
        RaiseOvertimeAuthorizationsRequest request,
        [FromServices] ICommandHandler<RaiseOvertimeAuthorizationsCommand, Result<IReadOnlyList<OvertimeAuthorizationDto>>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToCommand(), cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : Problem(result.Error);
    }

    /// <summary>Changes the authorized minutes or reason, until the day has passed.</summary>
    /// <response code="403">It is your own OT (BR-09).</response>
    /// <response code="409">It is cancelled, or its date has passed.</response>
    [HttpPut("{publicId:guid}")]
    [Authorize(Policy = Permissions.Overtime.Authorize)]
    [ProducesResponseType<OvertimeAuthorizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Update(
        Guid publicId,
        UpdateOvertimeAuthorizationRequest request,
        [FromServices] ICommandHandler<UpdateOvertimeAuthorizationCommand, Result<OvertimeAuthorizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToCommand(publicId), cancellationToken));

    /// <summary>Withdraws an authorization, until the day has passed.</summary>
    /// <response code="403">It is your own OT (BR-09).</response>
    /// <response code="409">It is already cancelled, or its date has passed.</response>
    [HttpPost("{publicId:guid}/cancel")]
    [Authorize(Policy = Permissions.Overtime.Authorize)]
    [ProducesResponseType<OvertimeAuthorizationDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Cancel(
        Guid publicId,
        [FromServices] ICommandHandler<CancelOvertimeAuthorizationCommand, Result<OvertimeAuthorizationDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new CancelOvertimeAuthorizationCommand(publicId), cancellationToken));
}
