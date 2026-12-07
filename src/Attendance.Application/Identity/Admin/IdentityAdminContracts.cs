using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;

namespace Attendance.Application.Identity.Admin;

/// <summary>Reads and writes of user management (screen 33, FR-8.1, FR-8.2).</summary>
public interface IIdentityAdminRepository
{
    /// <summary>Accounts matching the filter, by email. Not tracked.</summary>
    Task<PagedResult<UserAccountDto>> ListUsersAsync(UserListFilter filter, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>One account as the screen shows it, or null. Not tracked.</summary>
    Task<UserAccountDto?> GetUserAsync(Guid publicId, CancellationToken cancellationToken);

    /// <summary>The account with its employee and every role row, removed ones included. Tracked.</summary>
    Task<User?> FindUserForUpdateAsync(Guid publicId, CancellationToken cancellationToken);

    Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken);

    /// <summary>The roles with these PublicIds. Tracked.</summary>
    Task<IReadOnlyList<Role>> FindRolesAsync(IReadOnlyCollection<Guid> publicIds, CancellationToken cancellationToken);

    /// <summary>The role with every grant row and its permission, removed grants included. Tracked.</summary>
    Task<Role?> FindRoleForUpdateAsync(Guid publicId, CancellationToken cancellationToken);

    /// <summary>Every role by name, with its live grants and how many active accounts hold it. Not tracked.</summary>
    Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken cancellationToken);

    /// <summary>The permission rows with these codes. Tracked.</summary>
    Task<IReadOnlyList<Permission>> FindPermissionsAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken);

    /// <summary>
    /// Active accounts holding <paramref name="permissionCode"/> through some role other than
    /// <paramref name="exceptRoleId"/>: who would still hold it if that role lost it.
    /// </summary>
    Task<int> CountActiveHoldersAsync(string permissionCode, long exceptRoleId, CancellationToken cancellationToken);

    /// <summary>The internal IDs of the roles the user holds now.</summary>
    Task<IReadOnlySet<long>> FindRoleIdsHeldByAsync(long userId, CancellationToken cancellationToken);

    /// <summary>Active employees with no login account, matching a code or name, for linking a new account. Not tracked.</summary>
    Task<IReadOnlyList<UnlinkedEmployeeDto>> ListUnlinkedEmployeesAsync(string? search, int take, CancellationToken cancellationToken);

    /// <summary>The employee's internal ID, active flag and whether a login is already linked; null if there is none.</summary>
    Task<(long Id, bool IsActive, bool HasLogin, string? Email)?> FindEmployeeForLinkAsync(Guid publicId, CancellationToken cancellationToken);

    void AddUser(User user);

    void AddRole(Role role);
}

/// <summary>Filters of the user list; every one optional.</summary>
/// <param name="Search">Part of the email, employee code or name.</param>
public sealed record UserListFilter(string? Search, Guid? RoleId, bool? IsActive);

public sealed record UserRoleRefDto(Guid Id, string Name);

public sealed record UserEmployeeRefDto(Guid Id, string EmployeeCode, string FullName, string? DepartmentName, bool IsActive);

/// <summary>A login account (screen 33). Never carries the password hash, tokens or internal IDs.</summary>
/// <param name="IsLockedOut">Locked after too many failed sign-ins, until <see cref="LockoutEndUtc"/>.</param>
public sealed record UserAccountDto(
    Guid Id,
    string Email,
    UserEmployeeRefDto? Employee,
    IReadOnlyList<UserRoleRefDto> Roles,
    bool IsActive,
    bool IsLockedOut,
    DateTime? LockoutEndUtc,
    bool MustChangePassword,
    DateTime? LastLoginUtc,
    DateTime CreatedAt);

/// <summary>A role with the permission codes it grants (the matrix's column).</summary>
/// <param name="IsSystem">One of FR-8.1's built-in roles: its name is fixed; its grants may change.</param>
/// <param name="UserCount">Active accounts holding it.</param>
public sealed record RoleDto(Guid Id, string Name, string? Description, bool IsSystem, int UserCount, IReadOnlyList<string> Permissions);

/// <summary>One permission of the catalog (the matrix's row).</summary>
public sealed record PermissionDto(string Code, string Module, string Description);

public sealed record UnlinkedEmployeeDto(Guid Id, string EmployeeCode, string FullName, string? DepartmentName);

public sealed record ListUsersQuery(string? Search = null, Guid? RoleId = null, bool? IsActive = null, int Page = 1, int PageSize = 50)
    : IQuery<PagedResult<UserAccountDto>>
{
    public const int MaxPageSize = 200;
}

public sealed record GetUserQuery(Guid PublicId) : IQuery<Result<UserAccountDto>>;

public sealed record ListRolesQuery : IQuery<IReadOnlyList<RoleDto>>;

public sealed record ListPermissionsQuery : IQuery<IReadOnlyList<PermissionDto>>;

public sealed record ListUnlinkedEmployeesQuery(string? Search = null) : IQuery<IReadOnlyList<UnlinkedEmployeeDto>>
{
    public const int Take = 20;
}

/// <summary>
/// Creates a login account and emails it an invitation to choose a password (the admin never sees or sets one). An
/// employee may have at most one account; an admin account may have none.
/// </summary>
public sealed record CreateUserCommand(string Email, Guid? EmployeeId, IReadOnlyList<Guid> RoleIds, RequestOrigin Origin)
    : ICommand<Result<UserAccountDto>>
{
    public override string ToString() => $"{nameof(CreateUserCommand)} {{ RoleIds = {RoleIds.Count} }}";
}

/// <summary>Replaces the roles an account holds. Never your own (separation of duties, §2.6).</summary>
public sealed record SetUserRolesCommand(Guid PublicId, IReadOnlyList<Guid> RoleIds) : ICommand<Result<UserAccountDto>>;

/// <summary>
/// Stops an account signing in: its sessions end at once (every refresh token is revoked, and the API turns a
/// deactivated user's access token into a 401). Needs a reason (§4.5), written to the audit log. Never your own.
/// </summary>
public sealed record DeactivateUserCommand(Guid PublicId, string Reason, RequestOrigin Origin) : ICommand<Result<UserAccountDto>>;

/// <summary>Lets an account sign in again. Refused while its employee is deactivated (FR-1.5).</summary>
public sealed record ActivateUserCommand(Guid PublicId) : ICommand<Result<UserAccountDto>>;

/// <summary>Ends a lockout from failed sign-ins before it runs out.</summary>
public sealed record UnlockUserCommand(Guid PublicId) : ICommand<Result<UserAccountDto>>;

/// <summary>Emails the account a password-reset link (sent after the response, like "forgot password").</summary>
public sealed record SendPasswordResetLinkCommand(Guid PublicId, string ClientIp) : ICommand<Result>;

public sealed record CreateRoleCommand(string Name, string? Description, IReadOnlyList<string> Permissions) : ICommand<Result<RoleDto>>;

/// <summary>Renames or re-describes a role. A built-in role keeps its name.</summary>
public sealed record UpdateRoleCommand(Guid PublicId, string Name, string? Description) : ICommand<Result<RoleDto>>;

/// <summary>
/// Sets exactly which permissions a role grants (the permission matrix, FR-8.2). Taking any away needs a reason
/// (§4.5), written to the audit log with the codes added and removed. Holders get the change at their next token
/// refresh (at most 15 minutes). Refused when it would add permissions to a role you hold yourself, or leave no
/// active account able to manage users.
/// </summary>
public sealed record SetRolePermissionsCommand(Guid PublicId, IReadOnlyList<string> Permissions, string? Reason, RequestOrigin Origin)
    : ICommand<Result<RoleDto>>;

public static class IdentityAdminErrors
{
    public static readonly Error UserNotFound = new("user.not_found", "The user account was not found.", ErrorType.NotFound);

    public static readonly Error RoleNotFound = new("role.not_found", "The role was not found.", ErrorType.NotFound);

    public static readonly Error UnknownRole = new("user.role_not_found", "One of the chosen roles doesn't exist. Reload the page and choose again.", ErrorType.Validation);

    public static readonly Error UnknownPermission = new("role.permission_not_found", "One of the permissions isn't in the catalog.", ErrorType.Validation);

    public static readonly Error DuplicateEmail = new("user.duplicate_email", "An account already signs in with this email.", ErrorType.Conflict);

    public static readonly Error EmployeeNotFound = new("user.employee_not_found", "The employee was not found.", ErrorType.Validation);

    public static readonly Error EmployeeInactive = new(
        "user.employee_inactive", "The employee is deactivated. Reactivate the employee first, then their account.", ErrorType.Conflict);

    public static readonly Error EmployeeHasLogin = new("user.employee_has_login", "This employee already has a login account.", ErrorType.Conflict);

    public static readonly Error SelfChange = new(
        "user.self_change", "You can't change your own account's roles or status. Ask another administrator.", ErrorType.Forbidden);

    /// <summary>Hold-to-grant (security audit SA-01): only self-service permissions, or ones the caller holds.</summary>
    public static Error NotDelegable(IReadOnlyCollection<string> codes) => new(
        "role.not_delegable",
        $"You can only grant permissions you hold yourself. Ask someone who holds {string.Join(", ", codes)}.",
        ErrorType.Forbidden);

    /// <summary>Security audit SA-03: a login is bound to an employee only at the email HR recorded for them.</summary>
    public static readonly Error EmployeeEmailMismatch = new(
        "user.employee_email_mismatch",
        "A login for an employee must use the email on their employee record. Ask HR to record it first.",
        ErrorType.Validation);

    public static readonly Error SelfGrant = new(
        "role.self_grant",
        "You hold this role, so you can't add permissions to it. Ask another administrator (separation of duties).",
        ErrorType.Forbidden);

    public static readonly Error LastUserManager = new(
        "role.last_user_manager",
        "No active account would be left able to manage users. Give another account a role with user.manage first.",
        ErrorType.Conflict);

    public static readonly Error DuplicateRoleName = new("role.duplicate_name", "A role with this name already exists.", ErrorType.Conflict);

    public static readonly Error SystemRoleName = new("role.system_name", "A built-in role keeps its name.", ErrorType.Conflict);

    public static readonly Error ReasonRequired = new(
        "role.reason_required", "Say why these permissions are being taken away.", ErrorType.Validation);

    public static readonly Error AlreadyActive = new("user.already_active", "The account is already active.", ErrorType.Conflict);

    public static readonly Error AlreadyInactive = new("user.already_inactive", "The account is already deactivated.", ErrorType.Conflict);

    public static readonly Error Inactive = new("user.inactive", "The account is deactivated. Activate it first.", ErrorType.Conflict);
}
