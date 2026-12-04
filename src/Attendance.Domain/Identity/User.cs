using Attendance.Domain.Common;
using Attendance.Domain.Organization;

namespace Attendance.Domain.Identity;

/// <summary>A login account. Admins may have no employee record; an employee has at most one user.</summary>
public sealed class User : BaseEntity, IHasPublicId
{
    public const int EmailMaxLength = 256;

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    /// <summary>Stored normalized (see <see cref="NormalizeEmail"/>) so uniqueness doesn't depend on how it was typed.</summary>
    public required string Email
    {
        get;
        set => field = NormalizeEmail(value);
    }

    public required string PasswordHash { get; set; }

    public long? EmployeeId { get; set; }

    public Employee? Employee { get; set; }

    public bool IsActive { get; set; } = true;

    public bool MustChangePassword { get; set; }

    public int FailedLoginCount { get; set; }

    public DateTime? LockoutEndUtc { get; set; }

    public DateTime? LastLoginUtc { get; set; }

    public ICollection<UserRole> UserRoles { get; } = [];

    /// <summary>The form <see cref="Email"/> is stored in. Look users up by the normalized value.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>True while a lockout from too many failed sign-ins is in force.</summary>
    public bool IsLockedOut(DateTime nowUtc) => LockoutEndUtc > nowUtc;

    /// <summary>
    /// Counts a failed sign-in. Reaching <paramref name="maxFailedAttempts"/> locks the account for
    /// <paramref name="lockoutDuration"/>. A lockout that has already expired starts a fresh count.
    /// </summary>
    /// <returns>True if this failure locked the account.</returns>
    public bool RegisterFailedLogin(DateTime nowUtc, int maxFailedAttempts, TimeSpan lockoutDuration)
    {
        if (LockoutEndUtc <= nowUtc)
        {
            LockoutEndUtc = null;
            FailedLoginCount = 0;
        }

        FailedLoginCount++;
        if (FailedLoginCount < maxFailedAttempts)
        {
            return false;
        }

        LockoutEndUtc = nowUtc + lockoutDuration;
        return true;
    }

    /// <summary>Clears the failure count and any expired lockout, and records the sign-in time.</summary>
    public void RegisterSuccessfulLogin(DateTime nowUtc)
    {
        ClearLockout();
        LastLoginUtc = nowUtc;
    }

    /// <summary>Replaces the password with a new hash. The account no longer has to change it (screen 4).</summary>
    public void SetPassword(string passwordHash)
    {
        PasswordHash = passwordHash;
        MustChangePassword = false;
    }

    /// <summary>
    /// Makes the user hold exactly <paramref name="roles"/>: dropped roles are soft-deleted, re-given ones restored and
    /// new ones added. <see cref="UserRoles"/> must be loaded in full, removed rows included.
    /// </summary>
    /// <returns>True if anything changed.</returns>
    public bool SetRoles(IReadOnlyCollection<Role> roles)
    {
        var wanted = roles.ToDictionary(r => r.Id);
        var changed = false;
        foreach (var held in UserRoles)
        {
            if (wanted.Remove(held.RoleId))
            {
                if (held.IsDeleted)
                {
                    held.Restore();
                    changed = true;
                }
            }
            else if (!held.IsDeleted)
            {
                held.Remove();
                changed = true;
            }
        }

        foreach (var role in wanted.Values)
        {
            UserRoles.Add(new UserRole { User = this, Role = role });
            changed = true;
        }

        return changed;
    }

    /// <summary>Ends any lockout and resets the failure count.</summary>
    public void ClearLockout()
    {
        FailedLoginCount = 0;
        LockoutEndUtc = null;
    }
}
