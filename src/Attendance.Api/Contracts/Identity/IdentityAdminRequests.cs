namespace Attendance.Api.Contracts.Identity;

/// <param name="Search">Part of the email, employee code or name.</param>
public sealed record UserListRequest(string? Search, Guid? RoleId, bool? IsActive, int Page = 1, int PageSize = 50);

/// <param name="EmployeeId">The employee the account signs in for; omit for an account with no employee record (IT admin).</param>
public sealed record CreateUserRequest(string Email, Guid? EmployeeId, IReadOnlyList<Guid> RoleIds)
{
    public override string ToString() => $"{nameof(CreateUserRequest)} {{ RoleIds = {RoleIds?.Count} }}";
}

public sealed record SetUserRolesRequest(IReadOnlyList<Guid> RoleIds);

public sealed record DeactivateUserRequest(string Reason);

public sealed record CreateRoleRequest(string Name, string? Description, IReadOnlyList<string>? Permissions);

public sealed record UpdateRoleRequest(string Name, string? Description);

/// <param name="Reason">Required when any permission is taken away (§4.5); written to the audit log.</param>
public sealed record SetRolePermissionsRequest(IReadOnlyList<string> Permissions, string? Reason);

/// <param name="Values">Setting key to its new value as text, e.g. <c>{"shift.defaultGraceInMinutes": "10"}</c>.</param>
public sealed record UpdateSettingsRequest(IReadOnlyDictionary<string, string> Values);
