using Attendance.Api.Contracts.Processing;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Processing.Daily;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Processed attendance (FR-4): the daily register, its summary and one employee-date in full. Reading needs
/// <c>employee.read</c> and is data-scoped (FR-8.3): an employee sees their own days, a manager their reporting
/// tree, HR everyone. Processing writes these rows; nothing here changes them.
/// </summary>
[Route("api/attendance")]
public sealed class AttendanceController : ApiControllerBase
{
    /// <summary>A page of processed days in your scope, newest date first and then by employee code.</summary>
    [HttpGet("daily")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PagedResult<AttendanceDailyDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] AttendanceDailyListRequest request,
        [FromServices] IQueryHandler<ListAttendanceDailyQuery, PagedResult<AttendanceDailyDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <summary>How many of the matching processed days have each status, with late, anomaly and minute totals.</summary>
    [HttpGet("daily/summary")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<AttendanceDailySummaryDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Summary(
        [FromQuery] AttendanceDailySummaryRequest request,
        [FromServices] IQueryHandler<GetAttendanceDailySummaryQuery, AttendanceDailySummaryDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <summary>
    /// One employee-date in full: day type, effective shift, punch window, the raw punches in it, the processed
    /// values (null until processed) and the date's regularization requests.
    /// </summary>
    /// <response code="404">No such employee, or one outside your scope.</response>
    [HttpGet("day")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<AttendanceDayDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Day(
        [FromQuery] AttendanceDayRequest request,
        [FromServices] IQueryHandler<GetAttendanceDayQuery, Result<AttendanceDayDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToQuery(), cancellationToken));
}
