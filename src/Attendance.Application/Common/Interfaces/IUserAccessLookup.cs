using Attendance.Application.Common.Security;

namespace Attendance.Application.Common.Interfaces;

/// <summary>
/// A user's access as stored now: permissions from their roles in the database (not from an access token) and the
/// employee scope those give (FR-8.3). For work done later on someone's behalf, such as a report export, which must
/// stop when the person loses the access it was started with (security audit SA-09).
/// </summary>
public interface IUserAccessLookup
{
    /// <summary>The user's current access, or null if the account is inactive or doesn't exist.</summary>
    Task<StoredUserAccess?> FindActiveAsync(long userId, CancellationToken cancellationToken);
}

/// <param name="Permissions">The permission codes the user's live roles grant.</param>
/// <param name="Scope">Company-wide with <c>scope.company</c>, otherwise the user's employee record and reporting tree.</param>
public sealed record StoredUserAccess(IReadOnlySet<string> Permissions, EmployeeScope Scope)
{
    public bool HasPermission(string permissionCode) => Permissions.Contains(permissionCode);
}
