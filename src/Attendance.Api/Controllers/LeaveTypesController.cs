using Attendance.Api.Contracts.Leave;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Leave;
using Attendance.Application.Leave.LeaveTypes;
using Attendance.Domain.Identity;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Leave types and their policy (FR-6.1, screen 31). Any signed-in user can read them; changing them needs
/// <c>leave.configure</c>. They are retired, never deleted.
/// </summary>
[Route("api/leave-types")]
public sealed class LeaveTypesController : ApiControllerBase
{
    /// <summary>Lists leave types by name.</summary>
    /// <param name="isActive">True for active types only, false for retired ones only; omit for both.</param>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<LeaveTypeDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> List(
        [FromQuery] bool? isActive,
        [FromServices] IQueryHandler<ListLeaveTypesQuery, IReadOnlyList<LeaveTypeDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListLeaveTypesQuery(isActive), cancellationToken));

    [HttpGet("{publicId:guid}")]
    [ProducesResponseType<LeaveTypeDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetLeaveTypeQuery, Result<LeaveTypeDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetLeaveTypeQuery(publicId), cancellationToken));

    /// <response code="409">The code is already in use.</response>
    [HttpPost]
    [Authorize(Policy = Permissions.Leave.Configure)]
    [ProducesResponseType<LeaveTypeDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Create(
        LeaveTypeRequest request,
        [FromServices] ICommandHandler<CreateLeaveTypeCommand, Result<LeaveTypeDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToCreateCommand(), cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { publicId = result.Value.PublicId }, result.Value)
            : Problem(result.Error);
    }

    /// <summary>Replaces a leave type's policy. Applications already submitted keep their days and approval path.</summary>
    /// <response code="409">The new code is already in use.</response>
    [HttpPut("{publicId:guid}")]
    [Authorize(Policy = Permissions.Leave.Configure)]
    [ProducesResponseType<LeaveTypeDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Update(
        Guid publicId,
        LeaveTypeRequest request,
        [FromServices] ICommandHandler<UpdateLeaveTypeCommand, Result<LeaveTypeDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToUpdateCommand(publicId), cancellationToken));

    /// <summary>Retires a leave type: it takes no new applications; existing ones carry on.</summary>
    [HttpPost("{publicId:guid}/deactivate")]
    [Authorize(Policy = Permissions.Leave.Configure)]
    [ProducesResponseType<LeaveTypeDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Deactivate(
        Guid publicId,
        [FromServices] ICommandHandler<SetLeaveTypeActiveCommand, Result<LeaveTypeDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new SetLeaveTypeActiveCommand(publicId, IsActive: false), cancellationToken));

    [HttpPost("{publicId:guid}/activate")]
    [Authorize(Policy = Permissions.Leave.Configure)]
    [ProducesResponseType<LeaveTypeDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Activate(
        Guid publicId,
        [FromServices] ICommandHandler<SetLeaveTypeActiveCommand, Result<LeaveTypeDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new SetLeaveTypeActiveCommand(publicId, IsActive: true), cancellationToken));
}
