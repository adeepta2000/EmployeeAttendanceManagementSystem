using Attendance.Application.Common.Messaging;
using Attendance.Application.Dashboards;
using Attendance.Domain.Identity;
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
    [HttpGet("team")]
    [ProducesResponseType<DashboardDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> Team(
        [FromServices] IQueryHandler<GetTeamDashboardQuery, DashboardDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetTeamDashboardQuery(), cancellationToken));
}
