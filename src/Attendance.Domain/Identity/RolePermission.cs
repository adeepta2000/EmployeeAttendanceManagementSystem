using Attendance.Domain.Common;

namespace Attendance.Domain.Identity;

/// <summary>
/// A permission granted to a role. Revoking it soft-deletes the row (no hard deletes), and granting it again restores
/// the same row, since the key is (RoleId, PermissionId).
/// </summary>
public sealed class RolePermission : AuditableEntity, ISoftDeletable
{
    public long RoleId { get; set; }

    public Role Role { get; set; } = null!;

    public long PermissionId { get; set; }

    public Permission Permission { get; set; } = null!;

    public bool IsDeleted { get; private set; }

    internal void Remove() => IsDeleted = true;

    internal void Restore() => IsDeleted = false;
}
