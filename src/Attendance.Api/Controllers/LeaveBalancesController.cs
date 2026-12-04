using Attendance.Api.Contracts.Leave;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Leave;
using Attendance.Application.Leave.Balances;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Leave balances per employee, leave type and year (FR-6.2). Reading needs <c>employee.read</c> and is
/// data-scoped (FR-8.3); setting granted days needs <c>leave.configure</c>. Taken and pending days are moved
/// only by leave applications (BR-13).
/// </summary>
[Route("api/leave-balances")]
public sealed class LeaveBalancesController : ApiControllerBase
{
    /// <summary>Lists the balances in your scope for a year, by employee code then leave type.</summary>
    [HttpGet]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PagedResult<LeaveBalanceDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] LeaveBalanceListRequest request,
        [FromServices] IQueryHandler<ListLeaveBalancesQuery, PagedResult<LeaveBalanceDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <summary>Sets an employee's granted days of a leave type for a year, opening the balance if needed.</summary>
    /// <response code="400">Invalid figures, figures below the days already taken or pending, or an employee or leave type not found.</response>
    /// <response code="403">Your own balance (<c>leave_balance.self_change</c>): someone else in HR sets it.</response>
    /// <response code="409">A leave application moved days on the balance at the same moment: try again.</response>
    [HttpPut]
    [Authorize(Policy = Permissions.Leave.Configure)]
    [ProducesResponseType<LeaveBalanceDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Set(
        SetLeaveBalanceRequest request,
        [FromServices] ICommandHandler<SetLeaveBalanceCommand, Result<LeaveBalanceDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToCommand(), cancellationToken));

    /// <summary>
    /// Opens a year's balances for every active employee in your scope, for one leave type or all active ones:
    /// the annual entitlement plus allowed carry-forward from the year before. Existing balances are left alone.
    /// </summary>
    [HttpPost("initialize")]
    [Authorize(Policy = Permissions.Leave.Configure)]
    [ProducesResponseType<LeaveBalanceInitializationResult>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Initialize(
        InitializeLeaveBalancesRequest request,
        [FromServices] ICommandHandler<InitializeLeaveBalancesCommand, Result<LeaveBalanceInitializationResult>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToCommand(), cancellationToken));
}
