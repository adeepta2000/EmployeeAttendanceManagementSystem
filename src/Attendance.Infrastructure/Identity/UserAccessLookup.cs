using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Security;
using Attendance.Domain.Identity;
using Attendance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Identity;

internal sealed class UserAccessLookup(AttendanceDbContext db) : IUserAccessLookup
{
    public async Task<StoredUserAccess?> FindActiveAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive)
            .Select(u => new { u.EmployeeId })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return null;
        }

        // UserRoles and RolePermissions are soft-deletable, so the query filter leaves out removed grants.
        var permissions = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .SelectMany(ur => ur.Role.RolePermissions.Select(rp => rp.Permission.Code))
            .Distinct()
            .ToListAsync(cancellationToken);
        var codes = permissions.ToHashSet(StringComparer.Ordinal);

        if (codes.Contains(Permissions.Scope.Company))
        {
            return new StoredUserAccess(codes, EmployeeScope.Company);
        }

        if (user.EmployeeId is not { } self)
        {
            return new StoredUserAccess(codes, EmployeeScope.Restricted([]));
        }

        var tree = await ReportingTree.LoadAsync(db, self, cancellationToken);
        return new StoredUserAccess(codes, EmployeeScope.Restricted(tree.Append(self)));
    }
}
