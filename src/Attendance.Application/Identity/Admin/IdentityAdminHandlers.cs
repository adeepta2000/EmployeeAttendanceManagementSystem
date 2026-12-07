using System.Security.Cryptography;
using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Identity.Abstractions;
using Attendance.Application.Identity.ForgotPassword;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Attendance.Application.Identity.Admin;

internal sealed class ListUsersQueryValidator : AbstractValidator<ListUsersQuery>
{
    public ListUsersQueryValidator()
    {
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Page).InclusiveBetween(1, 10_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListUsersQuery.MaxPageSize);
    }
}

internal sealed class ListUnlinkedEmployeesQueryValidator : AbstractValidator<ListUnlinkedEmployeesQuery>
{
    public ListUnlinkedEmployeesQueryValidator()
    {
        RuleFor(q => q.Search).MaximumLength(100);
    }
}

internal sealed class CreateUserCommandValidator : AbstractValidator<CreateUserCommand>
{
    public CreateUserCommandValidator()
    {
        RuleFor(c => c.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress();
        RuleFor(c => c.RoleIds).NotEmpty().WithMessage("Choose at least one role.");
        RuleFor(c => c.RoleIds).Must(ids => ids is null || ids.Count <= 20);
        RuleForEach(c => c.RoleIds).NotEmpty();
    }
}

internal sealed class SetUserRolesCommandValidator : AbstractValidator<SetUserRolesCommand>
{
    public SetUserRolesCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.RoleIds).NotEmpty().WithMessage("Choose at least one role. To stop someone signing in, deactivate the account.");
        RuleFor(c => c.RoleIds).Must(ids => ids is null || ids.Count <= 20);
        RuleForEach(c => c.RoleIds).NotEmpty();
    }
}

internal sealed class DeactivateUserCommandValidator : AbstractValidator<DeactivateUserCommand>
{
    public const int ReasonMaxLength = 500;

    public DeactivateUserCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Reason)
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithMessage("Say why the account is being deactivated.")
            .MaximumLength(ReasonMaxLength);
    }
}

internal sealed class ActivateUserCommandValidator : AbstractValidator<ActivateUserCommand>
{
    public ActivateUserCommandValidator() => RuleFor(c => c.PublicId).NotEmpty();
}

internal sealed class UnlockUserCommandValidator : AbstractValidator<UnlockUserCommand>
{
    public UnlockUserCommandValidator() => RuleFor(c => c.PublicId).NotEmpty();
}

internal sealed class SendPasswordResetLinkCommandValidator : AbstractValidator<SendPasswordResetLinkCommand>
{
    public SendPasswordResetLinkCommandValidator() => RuleFor(c => c.PublicId).NotEmpty();
}

internal sealed class CreateRoleCommandValidator : AbstractValidator<CreateRoleCommand>
{
    public CreateRoleCommandValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(Role.NameMaxLength)
            .Matches("^[A-Za-z0-9][A-Za-z0-9 ._-]*$").WithMessage("Use letters, digits, spaces, dots, dashes or underscores.");
        RuleFor(c => c.Description).MaximumLength(Role.DescriptionMaxLength);
        RuleFor(c => c.Permissions).NotNull();
    }
}

internal sealed class UpdateRoleCommandValidator : AbstractValidator<UpdateRoleCommand>
{
    public UpdateRoleCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Name).NotEmpty().MaximumLength(Role.NameMaxLength)
            .Matches("^[A-Za-z0-9][A-Za-z0-9 ._-]*$").WithMessage("Use letters, digits, spaces, dots, dashes or underscores.");
        RuleFor(c => c.Description).MaximumLength(Role.DescriptionMaxLength);
    }
}

internal sealed class SetRolePermissionsCommandValidator : AbstractValidator<SetRolePermissionsCommand>
{
    public const int ReasonMaxLength = 500;

    public SetRolePermissionsCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
        RuleFor(c => c.Permissions).NotNull();
        RuleFor(c => c.Permissions).Must(p => p is null || p.Count <= Domain.Identity.Permissions.All.Count);
        RuleFor(c => c.Reason).MaximumLength(ReasonMaxLength);
    }
}

internal sealed class ListUsersQueryHandler(IIdentityAdminRepository repository) : IQueryHandler<ListUsersQuery, PagedResult<UserAccountDto>>
{
    public Task<PagedResult<UserAccountDto>> HandleAsync(ListUsersQuery query, CancellationToken cancellationToken) =>
        repository.ListUsersAsync(new UserListFilter(query.Search?.Trim(), query.RoleId, query.IsActive), query.Page, query.PageSize, cancellationToken);
}

internal sealed class GetUserQueryHandler(IIdentityAdminRepository repository) : IQueryHandler<GetUserQuery, Result<UserAccountDto>>
{
    public async Task<Result<UserAccountDto>> HandleAsync(GetUserQuery query, CancellationToken cancellationToken) =>
        await repository.GetUserAsync(query.PublicId, cancellationToken) is { } user ? user : IdentityAdminErrors.UserNotFound;
}

internal sealed class ListRolesQueryHandler(IIdentityAdminRepository repository) : IQueryHandler<ListRolesQuery, IReadOnlyList<RoleDto>>
{
    public Task<IReadOnlyList<RoleDto>> HandleAsync(ListRolesQuery query, CancellationToken cancellationToken) =>
        repository.ListRolesAsync(cancellationToken);
}

/// <summary>The catalog itself (<see cref="Domain.Identity.Permissions.All"/>), which the seeder keeps the table in step with.</summary>
internal sealed class ListPermissionsQueryHandler : IQueryHandler<ListPermissionsQuery, IReadOnlyList<PermissionDto>>
{
    public Task<IReadOnlyList<PermissionDto>> HandleAsync(ListPermissionsQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PermissionDto>>([.. Domain.Identity.Permissions.All.Select(p => new PermissionDto(p.Code, p.Module, p.Description))]);
}

internal sealed class ListUnlinkedEmployeesQueryHandler(IIdentityAdminRepository repository)
    : IQueryHandler<ListUnlinkedEmployeesQuery, IReadOnlyList<UnlinkedEmployeeDto>>
{
    public Task<IReadOnlyList<UnlinkedEmployeeDto>> HandleAsync(ListUnlinkedEmployeesQuery query, CancellationToken cancellationToken) =>
        repository.ListUnlinkedEmployeesAsync(query.Search?.Trim(), ListUnlinkedEmployeesQuery.Take, cancellationToken);
}

internal sealed class CreateUserCommandHandler(
    IIdentityAdminRepository repository,
    IPasswordHasher passwordHasher,
    IUserContextService userContext,
    IUnitOfWork unitOfWork,
    IBackgroundWorkQueue backgroundWork,
    ILogger<CreateUserCommandHandler> logger)
    : ICommandHandler<CreateUserCommand, Result<UserAccountDto>>
{
    public async Task<Result<UserAccountDto>> HandleAsync(CreateUserCommand command, CancellationToken cancellationToken)
    {
        var email = User.NormalizeEmail(command.Email);
        if (await repository.EmailExistsAsync(email, cancellationToken))
        {
            return IdentityAdminErrors.DuplicateEmail;
        }

        var roles = await repository.FindRolesAsync([.. command.RoleIds.Distinct()], cancellationToken);
        if (roles.Count != command.RoleIds.Distinct().Count())
        {
            return IdentityAdminErrors.UnknownRole;
        }

        if (PermissionDelegation.NotDelegable(
                await userContext.GetCurrentAsync(cancellationToken), roles.SelectMany(r => r.GrantedCodes)) is { Count: > 0 } withheld)
        {
            return IdentityAdminErrors.NotDelegable(withheld);
        }

        long? employeeId = null;
        if (command.EmployeeId is { } employeePublicId)
        {
            var employee = await repository.FindEmployeeForLinkAsync(employeePublicId, cancellationToken);
            if (employee is null)
            {
                return IdentityAdminErrors.EmployeeNotFound;
            }

            if (!employee.Value.IsActive)
            {
                return IdentityAdminErrors.EmployeeInactive;
            }

            if (employee.Value.HasLogin)
            {
                return IdentityAdminErrors.EmployeeHasLogin;
            }

            // Binding a login to someone's employee record lets its holder act as them, so the invitation must go to
            // the address HR recorded for that person, not to one the account creator chose (SA-03).
            if (employee.Value.Email is not { } recorded || User.NormalizeEmail(recorded) != email)
            {
                return IdentityAdminErrors.EmployeeEmailMismatch;
            }

            employeeId = employee.Value.Id;
        }

        // Nobody knows this password, the admin included: the invitation link is the only way to set one.
        var user = new User
        {
            Email = email,
            PasswordHash = passwordHasher.Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            EmployeeId = employeeId,
        };
        user.SetRoles(roles);
        repository.AddUser(user);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            // A concurrent create took the email or the employee first.
            unitOfWork.DiscardChanges();
            return await repository.EmailExistsAsync(email, cancellationToken)
                ? IdentityAdminErrors.DuplicateEmail
                : IdentityAdminErrors.EmployeeHasLogin;
        }

        var clientIp = command.Origin.IpAddress ?? "unknown";
        if (!backgroundWork.TryEnqueue(
                "account-invitation",
                (services, ct) => services.GetRequiredService<PasswordResetLinkIssuer>().IssueAsync(email, clientIp, invitation: true, ct)))
        {
            logger.LogWarning("The invitation for user {UserId} was dropped: the background queue is full", user.PublicId);
        }

        logger.LogInformation("User {UserId} created with {RoleCount} roles", user.PublicId, roles.Count);
        return (await repository.GetUserAsync(user.PublicId, cancellationToken))!;
    }
}

internal sealed class SetUserRolesCommandHandler(IIdentityAdminRepository repository, IUserContextService userContext, IUnitOfWork unitOfWork)
    : ICommandHandler<SetUserRolesCommand, Result<UserAccountDto>>
{
    public async Task<Result<UserAccountDto>> HandleAsync(SetUserRolesCommand command, CancellationToken cancellationToken)
    {
        var user = await repository.FindUserForUpdateAsync(command.PublicId, cancellationToken);
        if (user is null)
        {
            return IdentityAdminErrors.UserNotFound;
        }

        // Separation of duties (§2.6): granting yourself a role is privilege escalation, and taking your own away is a lockout.
        var current = await userContext.GetCurrentAsync(cancellationToken);
        if (user.Id == current.UserId)
        {
            return IdentityAdminErrors.SelfChange;
        }

        var ids = command.RoleIds.Distinct().ToList();
        var roles = await repository.FindRolesAsync(ids, cancellationToken);
        if (roles.Count != ids.Count)
        {
            return IdentityAdminErrors.UnknownRole;
        }

        // Only roles being added are checked: taking a role away never grants anything.
        var held = user.UserRoles.Where(ur => !ur.IsDeleted).Select(ur => ur.RoleId).ToHashSet();
        if (PermissionDelegation.NotDelegable(current, roles.Where(r => !held.Contains(r.Id)).SelectMany(r => r.GrantedCodes)) is { Count: > 0 } withheld)
        {
            return IdentityAdminErrors.NotDelegable(withheld);
        }

        if (user.SetRoles(roles))
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return (await repository.GetUserAsync(user.PublicId, cancellationToken))!;
    }
}

internal sealed class DeactivateUserCommandHandler(
    IIdentityAdminRepository repository,
    IRefreshTokenRepository refreshTokens,
    IUserContextService userContext,
    AuditTrail audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<DeactivateUserCommand, Result<UserAccountDto>>
{
    public async Task<Result<UserAccountDto>> HandleAsync(DeactivateUserCommand command, CancellationToken cancellationToken)
    {
        var user = await repository.FindUserForUpdateAsync(command.PublicId, cancellationToken);
        if (user is null)
        {
            return IdentityAdminErrors.UserNotFound;
        }

        var current = await userContext.GetCurrentAsync(cancellationToken);
        if (user.Id == current.UserId)
        {
            return IdentityAdminErrors.SelfChange;
        }

        if (!user.IsActive)
        {
            return IdentityAdminErrors.AlreadyInactive;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        user.IsActive = false;
        foreach (var token in await refreshTokens.GetUnrevokedForUserAsync(user.Id, cancellationToken))
        {
            token.Revoke(now);
        }

        await audit.RecordAsync(
            nameof(User), user.PublicId.ToString(), "Deactivate",
            new { IsActive = true }, new { IsActive = false, Reason = command.Reason.Trim() },
            command.Origin, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return (await repository.GetUserAsync(user.PublicId, cancellationToken))!;
    }
}

internal sealed class ActivateUserCommandHandler(IIdentityAdminRepository repository, IUserContextService userContext, IUnitOfWork unitOfWork)
    : ICommandHandler<ActivateUserCommand, Result<UserAccountDto>>
{
    public async Task<Result<UserAccountDto>> HandleAsync(ActivateUserCommand command, CancellationToken cancellationToken)
    {
        var user = await repository.FindUserForUpdateAsync(command.PublicId, cancellationToken);
        if (user is null)
        {
            return IdentityAdminErrors.UserNotFound;
        }

        var current = await userContext.GetCurrentAsync(cancellationToken);
        if (user.Id == current.UserId)
        {
            return IdentityAdminErrors.SelfChange;
        }

        if (user.IsActive)
        {
            return IdentityAdminErrors.AlreadyActive;
        }

        if (user.Employee is { IsActive: false })
        {
            return IdentityAdminErrors.EmployeeInactive;
        }

        user.IsActive = true;
        user.ClearLockout();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await repository.GetUserAsync(user.PublicId, cancellationToken))!;
    }
}

internal sealed class UnlockUserCommandHandler(IIdentityAdminRepository repository, IUnitOfWork unitOfWork)
    : ICommandHandler<UnlockUserCommand, Result<UserAccountDto>>
{
    public async Task<Result<UserAccountDto>> HandleAsync(UnlockUserCommand command, CancellationToken cancellationToken)
    {
        var user = await repository.FindUserForUpdateAsync(command.PublicId, cancellationToken);
        if (user is null)
        {
            return IdentityAdminErrors.UserNotFound;
        }

        if (user.FailedLoginCount != 0 || user.LockoutEndUtc is not null)
        {
            user.ClearLockout();
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return (await repository.GetUserAsync(user.PublicId, cancellationToken))!;
    }
}

internal sealed class SendPasswordResetLinkCommandHandler(
    IIdentityAdminRepository repository,
    IBackgroundWorkQueue backgroundWork,
    ILogger<SendPasswordResetLinkCommandHandler> logger)
    : ICommandHandler<SendPasswordResetLinkCommand, Result>
{
    public async Task<Result> HandleAsync(SendPasswordResetLinkCommand command, CancellationToken cancellationToken)
    {
        var user = await repository.GetUserAsync(command.PublicId, cancellationToken);
        if (user is null)
        {
            return Result.Failure(IdentityAdminErrors.UserNotFound);
        }

        if (!user.IsActive)
        {
            return Result.Failure(IdentityAdminErrors.Inactive);
        }

        var (email, clientIp) = (user.Email, command.ClientIp);
        if (!backgroundWork.TryEnqueue(
                "password-reset-link",
                (services, ct) => services.GetRequiredService<PasswordResetLinkIssuer>().IssueAsync(email, clientIp, ct)))
        {
            logger.LogWarning("The reset link for user {UserId} was dropped: the background queue is full", user.Id);
        }

        return Result.Success();
    }
}

internal sealed class CreateRoleCommandHandler(IIdentityAdminRepository repository, IUserContextService userContext, IUnitOfWork unitOfWork)
    : ICommandHandler<CreateRoleCommand, Result<RoleDto>>
{
    public async Task<Result<RoleDto>> HandleAsync(CreateRoleCommand command, CancellationToken cancellationToken)
    {
        var codes = command.Permissions.Distinct(StringComparer.Ordinal).ToList();
        var permissions = await repository.FindPermissionsAsync(codes, cancellationToken);
        if (permissions.Count != codes.Count)
        {
            return IdentityAdminErrors.UnknownPermission;
        }

        if (PermissionDelegation.NotDelegable(await userContext.GetCurrentAsync(cancellationToken), codes) is { Count: > 0 } withheld)
        {
            return IdentityAdminErrors.NotDelegable(withheld);
        }

        var role = new Role { Name = command.Name.Trim(), Description = Blank(command.Description) };
        role.SetPermissions(permissions);
        repository.AddRole(role);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            unitOfWork.DiscardChanges();
            return IdentityAdminErrors.DuplicateRoleName;
        }

        return RoleDtos.Find(await repository.ListRolesAsync(cancellationToken), role.PublicId);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

internal sealed class UpdateRoleCommandHandler(IIdentityAdminRepository repository, IUnitOfWork unitOfWork)
    : ICommandHandler<UpdateRoleCommand, Result<RoleDto>>
{
    public async Task<Result<RoleDto>> HandleAsync(UpdateRoleCommand command, CancellationToken cancellationToken)
    {
        var role = await repository.FindRoleForUpdateAsync(command.PublicId, cancellationToken);
        if (role is null)
        {
            return IdentityAdminErrors.RoleNotFound;
        }

        var name = command.Name.Trim();
        if (role.IsSystem && !string.Equals(role.Name, name, StringComparison.Ordinal))
        {
            return IdentityAdminErrors.SystemRoleName;
        }

        role.Name = name;
        role.Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim();

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            unitOfWork.DiscardChanges();
            return IdentityAdminErrors.DuplicateRoleName;
        }

        return RoleDtos.Find(await repository.ListRolesAsync(cancellationToken), role.PublicId);
    }
}

internal sealed class SetRolePermissionsCommandHandler(
    IIdentityAdminRepository repository,
    IUserContextService userContext,
    AuditTrail audit,
    IUnitOfWork unitOfWork,
    ILogger<SetRolePermissionsCommandHandler> logger)
    : ICommandHandler<SetRolePermissionsCommand, Result<RoleDto>>
{
    public async Task<Result<RoleDto>> HandleAsync(SetRolePermissionsCommand command, CancellationToken cancellationToken)
    {
        var role = await repository.FindRoleForUpdateAsync(command.PublicId, cancellationToken);
        if (role is null)
        {
            return IdentityAdminErrors.RoleNotFound;
        }

        var codes = command.Permissions.Distinct(StringComparer.Ordinal).ToList();
        var permissions = await repository.FindPermissionsAsync(codes, cancellationToken);
        if (permissions.Count != codes.Count)
        {
            return IdentityAdminErrors.UnknownPermission;
        }

        var before = role.GrantedCodes;
        var adding = codes.Any(code => !before.Contains(code));
        var removing = before.Where(code => !codes.Contains(code, StringComparer.Ordinal)).ToList();
        if (!adding && removing.Count == 0)
        {
            return RoleDtos.Find(await repository.ListRolesAsync(cancellationToken), role.PublicId);
        }

        // Separation of duties: nobody widens their own access. Narrowing it is allowed.
        var current = await userContext.GetCurrentAsync(cancellationToken);
        if (adding && (await repository.FindRoleIdsHeldByAsync(current.UserId, cancellationToken)).Contains(role.Id))
        {
            return IdentityAdminErrors.SelfGrant;
        }

        if (PermissionDelegation.NotDelegable(current, codes.Where(code => !before.Contains(code))) is { Count: > 0 } withheld)
        {
            return IdentityAdminErrors.NotDelegable(withheld);
        }

        if (removing.Count > 0 && string.IsNullOrWhiteSpace(command.Reason))
        {
            return IdentityAdminErrors.ReasonRequired;
        }

        if (removing.Contains(Domain.Identity.Permissions.User.Manage)
            && await repository.CountActiveHoldersAsync(Domain.Identity.Permissions.User.Manage, role.Id, cancellationToken) == 0)
        {
            return IdentityAdminErrors.LastUserManager;
        }

        var (added, removed) = role.SetPermissions(permissions);
        await audit.RecordAsync(
            nameof(Role), role.PublicId.ToString(), "Permissions",
            new { Permissions = before.Order(StringComparer.Ordinal) },
            new { Added = added, Removed = removed, Reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim() },
            command.Origin, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Role {RoleId}: {Added} permissions granted, {Removed} revoked", role.PublicId, added.Count, removed.Count);
        return RoleDtos.Find(await repository.ListRolesAsync(cancellationToken), role.PublicId);
    }
}

/// <summary>
/// Hold-to-grant (security audit SA-01): managing users lets you hand out self-service permissions and the ones you
/// hold yourself, never more. Without it a user manager could create a role with any permission and an account at an
/// email they control, and so obtain every permission in two steps that no self-grant check sees.
/// </summary>
internal static class PermissionDelegation
{
    /// <returns>The codes in <paramref name="codes"/> the caller may not grant, sorted; empty when all are allowed.</returns>
    public static IReadOnlyList<string> NotDelegable(UserContext caller, IEnumerable<string> codes) =>
        [.. codes
            .Where(code => !Domain.Identity.Permissions.SelfService.Contains(code) && !caller.HasPermission(code))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
}

internal static class RoleDtos
{
    public static RoleDto Find(IReadOnlyList<RoleDto> roles, Guid publicId) => roles.Single(r => r.Id == publicId);
}
