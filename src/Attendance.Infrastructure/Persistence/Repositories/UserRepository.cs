using System.Text.Json;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Identity.Abstractions;
using Attendance.Domain.Auditing;
using Attendance.Domain.Identity;
using Attendance.Infrastructure.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class UserRepository(AttendanceDbContext db, ICurrentUser currentUser, IRequestContext request) : IUserRepository
{
    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = User.NormalizeEmail(email);
        return db.Users
            .Include(u => u.Employee)
            .SingleOrDefaultAsync(u => u.Email == normalized, cancellationToken);
    }

    public Task<User?> FindByIdAsync(long userId, CancellationToken cancellationToken) =>
        db.Users
            .Include(u => u.Employee)
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);

    public Task<User?> FindByEmployeeIdAsync(long employeeId, CancellationToken cancellationToken) =>
        db.Users.SingleOrDefaultAsync(u => u.EmployeeId == employeeId, cancellationToken);

    public async Task<IReadOnlyList<string>> GetPermissionCodesAsync(long userId, CancellationToken cancellationToken) =>
        await db.UserRoles
            .Where(ur => ur.UserId == userId)
            .SelectMany(ur => ur.Role.RolePermissions.Select(rp => rp.Permission.Code))
            .Distinct()
            .OrderBy(code => code)
            .ToListAsync(cancellationToken);

    public async Task<FailedSignIn> RegisterFailedLoginAsync(
        User user, DateTime nowUtc, int maxFailedAttempts, TimeSpan lockoutDuration, CancellationToken cancellationToken)
    {
        var lockoutEndUtc = nowUtc + lockoutDuration;
        var actor = currentUser.UserId ?? AuditableEntityInterceptor.SystemActor;

        // The increment happens in the database, so N parallel wrong guesses add N (security audit SA-10). The rule is
        // User.RegisterFailedLogin's: an expired lockout restarts the count; reaching the limit locks (or re-locks).
        var row = (await db.Database.SqlQuery<FailedLoginRow>($"""
            UPDATE u
            SET FailedLoginCount = c.NewCount,
                LockoutEndUtc = CASE
                    WHEN c.NewCount >= {maxFailedAttempts} THEN {lockoutEndUtc}
                    WHEN u.LockoutEndUtc <= {nowUtc} THEN NULL
                    ELSE u.LockoutEndUtc END,
                UpdatedAt = {nowUtc},
                UpdatedBy = {actor}
            OUTPUT inserted.FailedLoginCount, inserted.LockoutEndUtc, inserted.UpdatedAt, inserted.UpdatedBy
            FROM Users AS u
            CROSS APPLY (SELECT CASE WHEN u.LockoutEndUtc <= {nowUtc} THEN 1 ELSE u.FailedLoginCount + 1 END AS NewCount) AS c
            WHERE u.Id = {user.Id}
            """).ToListAsync(cancellationToken)).Single();

        var storedLockoutEnd = row.LockoutEndUtc is { } end ? DateTime.SpecifyKind(end, DateTimeKind.Utc) : (DateTime?)null;
        var lockedOut = row.FailedLoginCount >= maxFailedAttempts;

        // Bring the tracked user in line with the row, current and original values alike, so the unit of work sees no
        // change to save and the FailedLoginCount concurrency token matches the database.
        var entry = db.Entry(user);
        Sync(entry.Property(u => u.FailedLoginCount), row.FailedLoginCount);
        Sync(entry.Property(u => u.LockoutEndUtc), storedLockoutEnd);
        Sync(entry.Property(u => u.UpdatedAt), DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc));
        Sync(entry.Property(u => u.UpdatedBy), row.UpdatedBy);

        if (lockedOut)
        {
            // The statement bypasses the audit interceptor, so a lockout gets a named entry of its own. Single failed
            // attempts aren't audited (the log has them); the lockout is the security event.
            var userName = Guid.TryParse(currentUser.UserId, out var callerPublicId)
                ? await db.Users.AsNoTracking().Where(u => u.PublicId == callerPublicId).Select(u => u.Email).SingleOrDefaultAsync(cancellationToken)
                : null;
            db.AuditLogs.Add(AuditLog.Record(
                nameof(User),
                user.PublicId.ToString(),
                LockoutAction,
                oldValues: null,
                JsonSerializer.Serialize(new { failedLoginCount = row.FailedLoginCount, lockoutEndUtc = storedLockoutEnd }, AuditJson),
                actor,
                userName,
                request.IpAddress,
                request.CorrelationId,
                nowUtc));
            await db.SaveChangesAsync(cancellationToken);
        }

        return new FailedSignIn(row.FailedLoginCount, storedLockoutEnd, lockedOut);
    }

    /// <summary>The audit action of an account locked by failed sign-ins.</summary>
    public const string LockoutAction = "Lockout";

    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web);

    private static void Sync<T>(PropertyEntry<User, T> property, T value)
    {
        property.CurrentValue = value;
        property.OriginalValue = value;
        property.IsModified = false;
    }

    private sealed class FailedLoginRow
    {
        public int FailedLoginCount { get; init; }

        public DateTime? LockoutEndUtc { get; init; }

        public DateTime UpdatedAt { get; init; }

        public string? UpdatedBy { get; init; }
    }
}
