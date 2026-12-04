using Attendance.Api.Contracts.Identity;
using Attendance.Api.Services;
using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Identity.Admin;
using Attendance.Domain.Identity;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Roles and the permission matrix (screen 33, FR-8.2). Needs <c>user.manage</c>. Authorization checks permissions,
/// never role names, so a role is only ever a bundle; changes reach its holders at their next token refresh.
/// </summary>
[Route("api/roles")]
[Authorize(Policy = Permissions.User.Manage)]
public sealed class RolesController : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<RoleDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> List(
        [FromServices] IQueryHandler<ListRolesQuery, IReadOnlyList<RoleDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListRolesQuery(), cancellationToken));

    /// <summary>The permission catalog: the matrix's rows.</summary>
    [HttpGet("permissions")]
    [ProducesResponseType<IReadOnlyList<PermissionDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> PermissionCatalog(
        [FromServices] IQueryHandler<ListPermissionsQuery, IReadOnlyList<PermissionDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListPermissionsQuery(), cancellationToken));

    /// <response code="409">The name is taken.</response>
    [HttpPost]
    [ProducesResponseType<RoleDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Create(
        CreateRoleRequest request,
        [FromServices] ICommandHandler<CreateRoleCommand, Result<RoleDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new CreateRoleCommand(request.Name, request.Description, request.Permissions ?? []), cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : Problem(result.Error);
    }

    /// <response code="409">The name is taken, or a built-in role's name was changed.</response>
    [HttpPut("{publicId:guid}")]
    [ProducesResponseType<RoleDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Update(
        Guid publicId,
        UpdateRoleRequest request,
        [FromServices] ICommandHandler<UpdateRoleCommand, Result<RoleDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new UpdateRoleCommand(publicId, request.Name, request.Description), cancellationToken));

    /// <summary>Sets exactly which permissions the role grants. Taking any away needs a reason.</summary>
    /// <response code="400">An unknown code, or permissions taken away without a reason.</response>
    /// <response code="403">Adding permissions to a role you hold.</response>
    /// <response code="409">No active account would be left able to manage users.</response>
    [HttpPut("{publicId:guid}/permissions")]
    [ProducesResponseType<RoleDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> SetPermissions(
        Guid publicId,
        SetRolePermissionsRequest request,
        [FromServices] ICommandHandler<SetRolePermissionsCommand, Result<RoleDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(
            new SetRolePermissionsCommand(publicId, request.Permissions ?? [], request.Reason, new RequestOrigin(HttpContext.GetClientIp(), HttpContext.TraceIdentifier)),
            cancellationToken));
}
