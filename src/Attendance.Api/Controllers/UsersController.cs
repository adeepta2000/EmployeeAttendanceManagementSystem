using Attendance.Api.Contracts.Identity;
using Attendance.Api.Services;
using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Identity.Admin;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// Login accounts (screen 33, FR-8.1). Everything needs <c>user.manage</c>. Nobody changes their own roles or status
/// (separation of duties), and an admin never sees or sets a password: a new account gets an emailed invitation, an
/// existing one a reset link. Accounts are deactivated, never deleted.
/// </summary>
[Route("api/users")]
[Authorize(Policy = Permissions.User.Manage)]
public sealed class UsersController : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<UserAccountDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> List(
        [FromQuery] UserListRequest request,
        [FromServices] IQueryHandler<ListUsersQuery, PagedResult<UserAccountDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListUsersQuery(request.Search, request.RoleId, request.IsActive, request.Page, request.PageSize), cancellationToken));

    /// <summary>Active employees without a login, to link a new account to (at most 20, by code).</summary>
    [HttpGet("unlinked-employees")]
    [ProducesResponseType<IReadOnlyList<UnlinkedEmployeeDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> UnlinkedEmployees(
        [FromQuery] string? search,
        [FromServices] IQueryHandler<ListUnlinkedEmployeesQuery, IReadOnlyList<UnlinkedEmployeeDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListUnlinkedEmployeesQuery(search), cancellationToken));

    [HttpGet("{publicId:guid}")]
    [ProducesResponseType<UserAccountDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetUserQuery, Result<UserAccountDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetUserQuery(publicId), cancellationToken));

    /// <summary>Creates an account and emails it an invitation to choose a password.</summary>
    /// <response code="409">The email is taken, or the employee already has a login or is deactivated.</response>
    [HttpPost]
    [ProducesResponseType<UserAccountDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Create(
        CreateUserRequest request,
        [FromServices] ICommandHandler<CreateUserCommand, Result<UserAccountDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new CreateUserCommand(request.Email, request.EmployeeId, request.RoleIds ?? [], Origin()), cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { publicId = result.Value.Id }, result.Value)
            : Problem(result.Error);
    }

    /// <summary>Replaces the account's roles. Holders get the change at their next token refresh.</summary>
    /// <response code="403">Your own account.</response>
    [HttpPut("{publicId:guid}/roles")]
    [ProducesResponseType<UserAccountDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> SetRoles(
        Guid publicId,
        SetUserRolesRequest request,
        [FromServices] ICommandHandler<SetUserRolesCommand, Result<UserAccountDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new SetUserRolesCommand(publicId, request.RoleIds ?? []), cancellationToken));

    /// <summary>Stops the account signing in and ends its sessions. The reason goes to the audit log.</summary>
    /// <response code="403">Your own account.</response>
    [HttpPost("{publicId:guid}/deactivate")]
    [ProducesResponseType<UserAccountDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Deactivate(
        Guid publicId,
        DeactivateUserRequest request,
        [FromServices] ICommandHandler<DeactivateUserCommand, Result<UserAccountDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new DeactivateUserCommand(publicId, request.Reason ?? string.Empty, Origin()), cancellationToken));

    /// <response code="409">Already active, or the employee is deactivated.</response>
    [HttpPost("{publicId:guid}/activate")]
    [ProducesResponseType<UserAccountDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Activate(
        Guid publicId,
        [FromServices] ICommandHandler<ActivateUserCommand, Result<UserAccountDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new ActivateUserCommand(publicId), cancellationToken));

    /// <summary>Ends a lockout from failed sign-ins.</summary>
    [HttpPost("{publicId:guid}/unlock")]
    [ProducesResponseType<UserAccountDto>(StatusCodes.Status200OK, "application/json")]
    public async Task<IActionResult> Unlock(
        Guid publicId,
        [FromServices] ICommandHandler<UnlockUserCommand, Result<UserAccountDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new UnlockUserCommand(publicId), cancellationToken));

    /// <summary>Emails the account a password-reset link.</summary>
    [HttpPost("{publicId:guid}/password-reset")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> SendPasswordReset(
        Guid publicId,
        [FromServices] ICommandHandler<SendPasswordResetLinkCommand, Result> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new SendPasswordResetLinkCommand(publicId, HttpContext.GetClientIp()), cancellationToken);
        return result.IsSuccess ? Accepted() : Problem(result.Error);
    }

    private RequestOrigin Origin() => new(HttpContext.GetClientIp(), HttpContext.TraceIdentifier);
}
