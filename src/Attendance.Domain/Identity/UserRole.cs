using Attendance.Domain.Common;

namespace Attendance.Domain.Identity;

/// <summary>
/// A role held by a user. Taking a role away soft-deletes the row (no hard deletes), and giving it back restores
/// the same row, since the key is (UserId, RoleId).
/// </summary>
public sealed class UserRole : AuditableEntity, ISoftDeletable
{
    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public long RoleId { get; set; }

    public Role Role { get; set; } = null!;

    public bool IsDeleted { get; private set; }

    internal void Remove() => IsDeleted = true;

    internal void Restore() => IsDeleted = false;
}
