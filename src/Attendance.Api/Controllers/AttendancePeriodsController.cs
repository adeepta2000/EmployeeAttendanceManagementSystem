using Attendance.Api.Contracts.Reporting;
using Attendance.Api.Services;
using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Periods;
using Attendance.Domain.Identity;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Attendance months and their lock (FR-10). Once a month is locked, no punch, regularization, leave, OT change,
/// roster change or processing run can affect it; the handlers refuse with 409 <c>period.locked</c> (leave and OT
/// decisions with their own <c>leave.period_locked</c> / <c>overtime.period_locked</c>). Locking needs
/// <c>period.lock</c> (HR); unlocking needs <c>period.unlock</c> (HRManager only) and a reason. Both are audited.
/// </summary>
[Route("api/attendance-periods")]
public sealed class AttendancePeriodsController : ApiControllerBase
{
    /// <summary>The twelve months of a year with their lock state. Any signed-in user may read it.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AttendancePeriodDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] int year,
        [FromServices] IQueryHandler<ListAttendancePeriodsQuery, IReadOnlyList<AttendancePeriodDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListAttendancePeriodsQuery(year), cancellationToken));

    /// <summary>Locks a month that has ended (FR-10.1).</summary>
    /// <response code="400">The month hasn't ended yet.</response>
    /// <response code="409">Already locked.</response>
    [HttpPost("{year:int}/{month:int}/lock")]
    [Authorize(Policy = Permissions.Period.Lock)]
    [ProducesResponseType<AttendancePeriodDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Lock(
        int year,
        int month,
        [FromServices] ICommandHandler<LockAttendancePeriodCommand, Result<AttendancePeriodDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new LockAttendancePeriodCommand(year, month, Origin()), cancellationToken));

    /// <summary>Unlocks a locked month (FR-10.2). The reason is required and goes to the audit log.</summary>
    /// <response code="400">No reason.</response>
    /// <response code="403">Without <c>period.unlock</c>.</response>
    /// <response code="409">The month isn't locked.</response>
    [HttpPost("{year:int}/{month:int}/unlock")]
    [Authorize(Policy = Permissions.Period.Unlock)]
    [ProducesResponseType<AttendancePeriodDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Unlock(
        int year,
        int month,
        UnlockPeriodRequest request,
        [FromServices] ICommandHandler<UnlockAttendancePeriodCommand, Result<AttendancePeriodDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new UnlockAttendancePeriodCommand(year, month, request.Reason, Origin()), cancellationToken));

    private RequestOrigin Origin() => new(HttpContext.GetClientIp(), HttpContext.TraceIdentifier);
}
