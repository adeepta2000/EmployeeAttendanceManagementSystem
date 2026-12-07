using Attendance.Application.Identity.Abstractions;
using Attendance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Identity;

internal sealed class AccessSessionCheck(AttendanceDbContext db, TimeProvider timeProvider) : IAccessSessionCheck
{
    public Task<bool> IsLiveAsync(Guid userPublicId, Guid sessionId, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        // One indexed lookup (IX_RefreshTokens_FamilyId): a rotation leaves the family with a live token, while logout,
        // reuse detection, a password change or reset and a deactivation revoke them all.
        return db.RefreshTokens.AsNoTracking().AnyAsync(
            t => t.FamilyId == sessionId
                && t.RevokedUtc == null
                && t.ExpiresUtc > nowUtc
                && t.User.PublicId == userPublicId
                && t.User.IsActive,
            cancellationToken);
    }
}
