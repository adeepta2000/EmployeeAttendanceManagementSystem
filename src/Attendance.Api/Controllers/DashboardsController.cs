using Attendance.Application.Common.Messaging;
using Attendance.Application.Dashboards;
using Attendance.Domain.Identity;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// The dashboards (spec §4.4 "HR dashboard"): today live, a 30-day trend, departments worst first, and what needs
/// attention. Needs <c>report.view</c>.
/// </summary>
[Route("api/dashboards")]
[Authorize(Policy = Permissions.Report.View)]
public sealed class DashboardsController : ApiControllerBase
{
    /// <summary>The whole company. Also needs <c>scope.company</c> (HR).</summary>
    [HttpGet("company")]
    [Authorize(Policy = Permissions.Scope.Company)]
    [ProducesResponseType<DashboardDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> Company(
        [FromServices] IQueryHandler<GetCompanyDashboardQuery, DashboardDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetCompanyDashboardQuery(), cancellationToken));

    /// <summary>Your reporting tree, without yourself (FR-8.3). Empty when nobody reports to you.</summary>
    /// <param name="directOnly">Only your direct reports (screen 12), not their reports.</param>
    [HttpGet("team")]
    [ProducesResponseType<DashboardDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> Team(
        [FromQuery] bool? directOnly,
        [FromServices] IQueryHandler<GetTeamDashboardQuery, DashboardDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetTeamDashboardQuery(directOnly ?? false), cancellationToken));

    /// <summary>
    /// The people behind one of today's figures (the click-through), live from the punches: today isn't in the
    /// register until tonight's processing. <c>kind=Company</c> also needs <c>scope.company</c>.
    /// </summary>
    [HttpGet("today")]
    [ProducesResponseType<IReadOnlyList<LiveTodayEmployeeDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> Today(
        [FromQuery] DashboardKind kind,
        [FromQuery] LiveTodayFilter filter,
        [FromQuery] bool? directOnly,
        [FromServices] IQueryHandler<ListLiveTodayQuery, Result<IReadOnlyList<LiveTodayEmployeeDto>>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new ListLiveTodayQuery(kind, filter, directOnly ?? false), cancellationToken));
}
