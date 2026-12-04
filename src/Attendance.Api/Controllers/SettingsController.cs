using Attendance.Api.Contracts.Identity;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Settings;
using Attendance.Domain.Identity;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// System settings (screen 36): grace defaults for new shifts and notification toggles; the business time zone is
/// shown and fixed. Any signed-in user may read them (none is a secret; the shift editor uses the defaults); changing
/// them needs <c>settings.write</c>. OT rules have their own API (<c>api/overtime-rules</c>).
/// </summary>
[Route("api/settings")]
public sealed class SettingsController : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<SystemSettingsDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> Get(
        [FromServices] IQueryHandler<GetSystemSettingsQuery, SystemSettingsDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetSystemSettingsQuery(), cancellationToken));

    /// <summary>Changes the given settings, all or none.</summary>
    /// <response code="400">An unknown key or a value out of range; nothing changed.</response>
    [HttpPut]
    [Authorize(Policy = Permissions.Settings.Write)]
    [ProducesResponseType<SystemSettingsDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Update(
        UpdateSettingsRequest request,
        [FromServices] ICommandHandler<UpdateSystemSettingsCommand, Result<SystemSettingsDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new UpdateSystemSettingsCommand(request.Values ?? new Dictionary<string, string>()), cancellationToken));
}
