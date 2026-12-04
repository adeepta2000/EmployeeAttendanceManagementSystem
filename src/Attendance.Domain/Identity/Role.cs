using Attendance.Domain.Common;

namespace Attendance.Domain.Identity;

/// <summary>A named bundle of permissions (FR-8.2). Authorization checks permissions, never role names.</summary>
public sealed class Role : BaseEntity, IHasPublicId
{
    public const int NameMaxLength = 50;
    public const int DescriptionMaxLength = 250;

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>True for the built-in roles of FR-8.1 (Admin, HRManager, HROfficer, Manager, Employee).</summary>
    public bool IsSystem { get; set; }

    public ICollection<RolePermission> RolePermissions { get; } = [];

    /// <summary>The codes granted now (live rows; <see cref="RolePermissions"/> must be loaded with their permissions).</summary>
    public IReadOnlySet<string> GrantedCodes =>
        RolePermissions.Where(rp => !rp.IsDeleted).Select(rp => rp.Permission.Code).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Makes the role grant exactly <paramref name="permissions"/>: revoked grants are soft-deleted, re-granted ones
    /// restored and new ones added. <see cref="RolePermissions"/> must be loaded in full, removed rows included.
    /// </summary>
    /// <returns>The codes added and removed, in catalog order.</returns>
    public (IReadOnlyList<string> Added, IReadOnlyList<string> Removed) SetPermissions(IReadOnlyCollection<Permission> permissions)
    {
        var wanted = permissions.ToDictionary(p => p.Id);
        var added = new List<string>();
        var removed = new List<string>();

        foreach (var grant in RolePermissions)
        {
            if (wanted.Remove(grant.PermissionId))
            {
                if (grant.IsDeleted)
                {
                    grant.Restore();
                    added.Add(grant.Permission.Code);
                }
            }
            else if (!grant.IsDeleted)
            {
                grant.Remove();
                removed.Add(grant.Permission.Code);
            }
        }

        foreach (var permission in wanted.Values)
        {
            RolePermissions.Add(new RolePermission { Role = this, Permission = permission });
            added.Add(permission.Code);
        }

        return (Order(added), Order(removed));
    }

    private static List<string> Order(List<string> codes)
    {
        var order = Permissions.All.Select((p, i) => (p.Code, i)).ToDictionary(x => x.Code, x => x.i, StringComparer.Ordinal);
        return [.. codes.OrderBy(c => order.GetValueOrDefault(c, int.MaxValue)).ThenBy(c => c, StringComparer.Ordinal)];
    }
}
