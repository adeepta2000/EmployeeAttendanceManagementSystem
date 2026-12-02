using Attendance.Api.Contracts.Overtime;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Overtime;
using Attendance.Application.Overtime.Records;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Attendance.Api.Controllers;

/// <summary>
/// OT records (FR-5.6, BR-07): written by attendance processing, one per employee-date with OT that counts.
/// The employee's manager approves or rejects them (<c>overtime.approve</c>); HR releases one above a cap for
/// payroll with a reason (<c>overtime.override</c>). Nobody decides or releases their own (BR-09). Every endpoint
/// is data-scoped (FR-8.3): a record of an employee outside your scope gets 404.
/// </summary>
[Route("api/overtime-records")]
public sealed class OvertimeRecordsController : ApiControllerBase
{
    /// <summary>
    /// Lists the records in your scope, newest date first. <c>status=Pending</c> is the approvals queue,
    /// <c>awaitingOverride=true</c> HR's cap review, <c>payrollReady=true</c> what may enter the payroll export.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PagedResult<OvertimeRecordDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] OvertimeRecordListRequest request,
        [FromServices] IQueryHandler<ListOvertimeRecordsQuery, PagedResult<OvertimeRecordDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <response code="404">No such record, or not one you can see.</response>
    [HttpGet("{publicId:guid}")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<OvertimeRecordDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetOvertimeRecordQuery, Result<OvertimeRecordDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetOvertimeRecordQuery(publicId), cancellationToken));

    /// <summary>
    /// Approves a pending record, with an optional comment (the body may be empty). A record above a cap still
    /// needs HR's override before payroll.
    /// </summary>
    /// <response code="403">Your own OT (BR-09), or your account has no employee record.</response>
    /// <response code="404">No such record, or not one you can see.</response>
    /// <response code="409">Already decided, or in a locked month.</response>
    [HttpPost("{publicId:guid}/approve")]
    [Authorize(Policy = Permissions.Overtime.Approve)]
    [ProducesResponseType<OvertimeRecordDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Approve(
        Guid publicId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] OvertimeDecisionRequest? request,
        [FromServices] ICommandHandler<ApproveOvertimeRecordCommand, Result<OvertimeRecordDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new ApproveOvertimeRecordCommand(publicId, request?.Comment), cancellationToken));

    /// <summary>Rejects a pending record; the comment saying why is required.</summary>
    /// <response code="403">Your own OT (BR-09), or your account has no employee record.</response>
    /// <response code="404">No such record, or not one you can see.</response>
    /// <response code="409">Already decided, or in a locked month.</response>
    [HttpPost("{publicId:guid}/reject")]
    [Authorize(Policy = Permissions.Overtime.Approve)]
    [ProducesResponseType<OvertimeRecordDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Reject(
        Guid publicId,
        OvertimeDecisionRequest request,
        [FromServices] ICommandHandler<RejectOvertimeRecordCommand, Result<OvertimeRecordDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new RejectOvertimeRecordCommand(publicId, request.Comment ?? string.Empty), cancellationToken));

    /// <summary>
    /// Releases a record above its daily or monthly cap for the payroll export, with the reason (BR-07). The
    /// minutes are never truncated; the record still needs its manager's approval.
    /// </summary>
    /// <response code="403">Your own OT (BR-09), or your account has no employee record.</response>
    /// <response code="404">No such record, or not one you can see.</response>
    /// <response code="409">Within its caps, already released, rejected, or in a locked month.</response>
    [HttpPost("{publicId:guid}/override-cap")]
    [Authorize(Policy = Permissions.Overtime.Override)]
    [ProducesResponseType<OvertimeRecordDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> OverrideCap(
        Guid publicId,
        OvertimeOverrideRequest request,
        [FromServices] ICommandHandler<OverrideOvertimeCapCommand, Result<OvertimeRecordDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new OverrideOvertimeCapCommand(publicId, request.Reason ?? string.Empty), cancellationToken));
}
