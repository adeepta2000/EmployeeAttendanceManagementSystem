using Attendance.Api.Contracts.Reporting;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Reporting.Exports;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Report exports generated in the background (FR-9.7). Each is visible to whoever requested it and nobody else
/// (404): the file holds what their data scope allowed when they asked. Needs <c>report.export</c>.
/// </summary>
[Route("api/report-exports")]
[Authorize(Policy = Permissions.Report.Export)]
public sealed class ReportExportsController : ApiControllerBase
{
    /// <summary>Your background exports, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ReportExportDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> List(
        [FromQuery] ReportExportListRequest request,
        [FromServices] IQueryHandler<ListReportExportsQuery, PagedResult<ReportExportDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListReportExportsQuery(request.Page, request.PageSize), cancellationToken));

    /// <summary>One export's status: Queued, Running, Succeeded (download it) or Failed.</summary>
    /// <response code="404">No such export, or someone else's.</response>
    [HttpGet("{publicId:guid}")]
    [ProducesResponseType<ReportExportDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetReportExportQuery, Result<ReportExportDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetReportExportQuery(publicId), cancellationToken));

    /// <summary>Downloads a finished export.</summary>
    /// <response code="404">No such export, or someone else's.</response>
    /// <response code="409">Not finished, or it failed.</response>
    [HttpGet("{publicId:guid}/download")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Download(
        Guid publicId,
        [FromServices] IQueryHandler<DownloadReportExportQuery, Result<ReportFileStream>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new DownloadReportExportQuery(publicId), cancellationToken);
        return result.IsSuccess
            ? File(result.Value.Content, result.Value.ContentType, result.Value.FileName)
            : Problem(result.Error);
    }
}
