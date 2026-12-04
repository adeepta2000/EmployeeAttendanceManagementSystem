using Attendance.Api.Contracts.Capture;
using Attendance.Api.Services;
using Attendance.Application.Capture;
using Attendance.Application.Capture.PunchImport;
using Attendance.Application.Capture.Punches;
using Attendance.Application.Common.Files;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Raw punches (FR-3). Punching in and out needs <c>attendance.punch</c> and always records the caller's
/// own punch at the server's time. Device imports need <c>attendance.import</c>. Reading needs
/// <c>employee.read</c> and is data-scoped (FR-8.3). Raw punches are immutable: there is no update or delete.
/// </summary>
[Route("api/punches")]
public sealed class PunchesController : ApiControllerBase
{
    private const long ImportRequestLimit = PunchImportLimits.MaxFileBytes + 64 * 1024;

    /// <summary>
    /// Punches in or out now (FR-3.1). The time is the server's clock; the request can't set it. At a work
    /// location with a geofence the punch must carry a location inside it (FR-3.2).
    /// </summary>
    /// <response code="400">Invalid fields, no location at a geofenced work location, or a location outside it.</response>
    /// <response code="403">Your account has no active employee record to punch for.</response>
    [HttpPost]
    [Authorize(Policy = Permissions.Attendance.Punch)]
    [ProducesResponseType<PunchDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> Punch(
        PunchRequest request,
        [FromServices] ICommandHandler<RecordPunchCommand, Result<PunchDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToCommand(HttpContext.GetClientIp()), cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { publicId = result.Value.PublicId }, result.Value)
            : Problem(result.Error);
    }

    /// <summary>
    /// Your punch status for the punch screen: the server's time, today's shift, your work location and its
    /// geofence, and the in punch you are punched in with, if any.
    /// </summary>
    /// <response code="403">Your account has no active employee record to punch for.</response>
    [HttpGet("me")]
    [Authorize(Policy = Permissions.Attendance.Punch)]
    [ProducesResponseType<MyPunchStatusDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> Me(
        [FromServices] IQueryHandler<GetMyPunchStatusQuery, Result<MyPunchStatusDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetMyPunchStatusQuery(), cancellationToken));

    /// <summary>Lists the raw punches in your scope over up to 92 Asia/Dhaka dates, by time.</summary>
    [HttpGet]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PagedResult<PunchDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] PunchListRequest request,
        [FromServices] IQueryHandler<ListPunchesQuery, PagedResult<PunchDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));

    /// <response code="404">No such punch, or not one you can see.</response>
    [HttpGet("{publicId:guid}")]
    [Authorize(Policy = Permissions.Employee.Read)]
    [ProducesResponseType<PunchDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetPunchQuery, Result<PunchDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetPunchQuery(publicId), cancellationToken));

    /// <summary>
    /// Imports punches from a biometric device export, a .csv or .json file in the multipart field
    /// <c>file</c> (FR-3.3). Idempotent: punches already stored (same employee and device record) are
    /// skipped, so importing the same file twice adds nothing. Valid rows are stored; invalid rows are listed.
    /// With <c>dryRun=true</c> nothing is stored: the answer is the preview of screen 34 (what would be imported, the
    /// duplicates, the row errors and the first rows), and the same file is sent again without it to commit.
    /// </summary>
    /// <response code="200">The file was read. Check <c>errors</c>: some or all rows may have failed.</response>
    /// <response code="400">The file itself was rejected: wrong type, too large, not UTF-8 text, malformed, or missing columns.</response>
    [HttpPost("import")]
    [Authorize(Policy = Permissions.Attendance.Import)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ImportRequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = ImportRequestLimit)]
    [ProducesResponseType<PunchImportResult>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Import(
        IFormFile file,
        [FromQuery] bool? dryRun,
        [FromServices] ICommandHandler<ImportPunchesCommand, Result<PunchImportResult>> handler,
        CancellationToken cancellationToken)
    {
        await using var content = file.OpenReadStream();
        var upload = new UploadedFile(file.FileName, file.ContentType, file.Length, content);
        return ToActionResult(await handler.HandleAsync(new ImportPunchesCommand(upload, HttpContext.GetClientIp(), dryRun ?? false), cancellationToken));
    }
}
