using Attendance.Api.Contracts.Processing;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Processing;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Attendance processing (FR-4.4, spec §2.7). It also runs nightly for the previous day and after every change
/// to its inputs; this endpoint runs it by hand for any date range up to today. Needs
/// <c>attendance.process</c> and covers only employees in your scope (FR-8.3).
/// </summary>
[Route("api/attendance/processing")]
public sealed class AttendanceProcessingController : ApiControllerBase
{
    /// <summary>Queues a processing run and returns at once with the background job's ID. Re-running a date is safe (FR-4.5).</summary>
    /// <response code="202">Queued.</response>
    /// <response code="400">Invalid range, future dates, or an employee or department not found in your scope.</response>
    [HttpPost]
    [Authorize(Policy = Permissions.Attendance.Process)]
    [ProducesResponseType<AttendanceProcessingQueuedDto>(StatusCodes.Status202Accepted, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Process(
        ProcessAttendanceRequest request,
        [FromServices] ICommandHandler<QueueAttendanceProcessingCommand, Result<AttendanceProcessingQueuedDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToCommand(), cancellationToken);
        return result.IsSuccess ? Accepted(result.Value) : Problem(result.Error);
    }

    /// <summary>
    /// What a run with this body would do, without running it: employee-days to calculate, days skipped and
    /// rows already processed (spec §4.4, the preview step). The body is the run's.
    /// </summary>
    /// <response code="400">Invalid range, future dates, or an employee or department not found in your scope.</response>
    [HttpPost("preview")]
    [Authorize(Policy = Permissions.Attendance.Process)]
    [ProducesResponseType<AttendanceProcessingPreviewDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Preview(
        ProcessAttendanceRequest request,
        [FromServices] IQueryHandler<PreviewAttendanceProcessingQuery, Result<AttendanceProcessingPreviewDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToPreviewQuery(), cancellationToken));

    /// <summary>Manual runs, newest first: your own, or everyone's with company scope.</summary>
    [HttpGet("runs")]
    [Authorize(Policy = Permissions.Attendance.Process)]
    [ProducesResponseType<PagedResult<ProcessingRunDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> ListRuns(
        [FromQuery] ProcessingRunListRequest request,
        [FromServices] IQueryHandler<ListProcessingRunsQuery, PagedResult<ProcessingRunDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <summary>One run's status, progress and result. Poll it while the run is Queued or Running.</summary>
    /// <response code="404">No such run, or someone else's without company scope.</response>
    [HttpGet("runs/{publicId:guid}")]
    [Authorize(Policy = Permissions.Attendance.Process)]
    [ProducesResponseType<ProcessingRunDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetRun(
        Guid publicId,
        [FromServices] IQueryHandler<GetProcessingRunQuery, Result<ProcessingRunDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetProcessingRunQuery(publicId), cancellationToken));
}
