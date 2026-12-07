using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Identity;

internal sealed class UserContextService(ICurrentUser currentUser, AttendanceDbContext db) : IUserContextService
{
    private UserContext? _current;
    private IReadOnlySet<long>? _reportingTree;

    public async Task<UserContext> GetCurrentAsync(CancellationToken cancellationToken)
    {
        if (_current is not null)
        {
            return _current;
        }

        if (!Guid.TryParse(currentUser.UserId, out var userPublicId))
        {
            throw new UnauthenticatedException();
        }

        // Authentication already refused a deactivated account's token (SA-04); this check stays as a second line.
        var user = await db.Users.AsNoTracking()
            .Where(u => u.PublicId == userPublicId && u.IsActive)
            .Select(u => new { u.Id, u.EmployeeId })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new UnauthenticatedException();

        _current = new UserContext(
            user.Id, userPublicId, user.EmployeeId, currentUser.Permissions.ToHashSet(StringComparer.Ordinal));
        return _current;
    }

    public async Task<IReadOnlySet<long>> GetReportingTreeAsync(CancellationToken cancellationToken)
    {
        if (_reportingTree is not null)
        {
            return _reportingTree;
        }

        var current = await GetCurrentAsync(cancellationToken);
        _reportingTree = current.EmployeeId is { } self
            ? await ReportingTree.LoadAsync(db, self, cancellationToken)
            : new HashSet<long>();
        return _reportingTree;
    }
}
