using Attendance.Application.Identity.Admin;
using Attendance.Domain.Identity;
using Attendance.Shared.Paging;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class IdentityAdminRepository(AttendanceDbContext db, TimeProvider timeProvider) : IIdentityAdminRepository
{
    public async Task<PagedResult<UserAccountDto>> ListUsersAsync(UserListFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking();
        if (!string.IsNullOrEmpty(filter.Search))
        {
            var search = filter.Search;
            users = users.Where(u =>
                u.Email.Contains(search)
                || (u.Employee != null
                    && (u.Employee.EmployeeCode.Contains(search)
                        || (u.Employee.FirstName + " " + u.Employee.LastName).Contains(search))));
        }

        if (filter.RoleId is { } roleId)
        {
            users = users.Where(u => u.UserRoles.Any(ur => ur.Role.PublicId == roleId));
        }

        if (filter.IsActive is { } isActive)
        {
            users = users.Where(u => u.IsActive == isActive);
        }

        var total = await users.CountAsync(cancellationToken);
        var rows = await Project(users.OrderBy(u => u.Email).Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        return new PagedResult<UserAccountDto>([.. rows.Select(ToDto)], page, pageSize, total);
    }

    public async Task<UserAccountDto?> GetUserAsync(Guid publicId, CancellationToken cancellationToken)
    {
        var row = await Project(db.Users.AsNoTracking().Where(u => u.PublicId == publicId)).SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : ToDto(row);
    }

    public Task<User?> FindUserForUpdateAsync(Guid publicId, CancellationToken cancellationToken) =>
        db.Users
            .Include(u => u.Employee)
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .SingleOrDefaultAsync(u => u.PublicId == publicId, cancellationToken);

    public Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(u => u.Email == normalizedEmail, cancellationToken);

    public async Task<IReadOnlyList<Role>> FindRolesAsync(IReadOnlyCollection<Guid> publicIds, CancellationToken cancellationToken)
    {
        var ids = publicIds.ToArray();
        // With their live grants, for the hold-to-grant check (SA-01).
        return await db.Roles
            .Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .Where(r => EF.Parameter(ids).Contains(r.PublicId))
            .ToListAsync(cancellationToken);
    }

    public Task<Role?> FindRoleForUpdateAsync(Guid publicId, CancellationToken cancellationToken) =>
        db.Roles
            .Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .IgnoreQueryFilters([ModelBuilderConventions.SoftDeleteFilter])
            .SingleOrDefaultAsync(r => r.PublicId == publicId, cancellationToken);

    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await db.Roles.AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new
            {
                r.PublicId,
                r.Name,
                r.Description,
                r.IsSystem,
                Users = db.UserRoles.Count(ur => ur.RoleId == r.Id && ur.User.IsActive),
                Codes = r.RolePermissions.Select(rp => rp.Permission.Code).ToList(),
            })
            .ToListAsync(cancellationToken);

        var order = Permissions.All.Select((p, i) => (p.Code, i)).ToDictionary(x => x.Code, x => x.i, StringComparer.Ordinal);
        return [.. roles.Select(r => new RoleDto(
            r.PublicId, r.Name, r.Description, r.IsSystem, r.Users,
            [.. r.Codes.OrderBy(c => order.GetValueOrDefault(c, int.MaxValue)).ThenBy(c => c, StringComparer.Ordinal)]))];
    }

    public async Task<IReadOnlyList<Permission>> FindPermissionsAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken)
    {
        var wanted = codes.ToArray();
        return await db.Permissions.Where(p => EF.Parameter(wanted).Contains(p.Code)).ToListAsync(cancellationToken);
    }

    public Task<int> CountActiveHoldersAsync(string permissionCode, long exceptRoleId, CancellationToken cancellationToken) =>
        db.Users.CountAsync(
            u => u.IsActive
                && u.UserRoles.Any(ur => ur.RoleId != exceptRoleId
                    && ur.Role.RolePermissions.Any(rp => rp.Permission.Code == permissionCode)),
            cancellationToken);

    public async Task<IReadOnlySet<long>> FindRoleIdsHeldByAsync(long userId, CancellationToken cancellationToken) =>
        (await db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync(cancellationToken)).ToHashSet();

    public async Task<IReadOnlyList<UnlinkedEmployeeDto>> ListUnlinkedEmployeesAsync(string? search, int take, CancellationToken cancellationToken)
    {
        var employees = db.Employees.AsNoTracking().Where(e => e.IsActive && !db.Users.Any(u => u.EmployeeId == e.Id));
        if (!string.IsNullOrEmpty(search))
        {
            employees = employees.Where(e => e.EmployeeCode.Contains(search) || (e.FirstName + " " + e.LastName).Contains(search));
        }

        return await employees
            .OrderBy(e => e.EmployeeCode)
            .Take(take)
            .Select(e => new UnlinkedEmployeeDto(e.PublicId, e.EmployeeCode, e.FirstName + " " + e.LastName, e.Department.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<(long Id, bool IsActive, bool HasLogin, string? Email)?> FindEmployeeForLinkAsync(Guid publicId, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.AsNoTracking()
            .Where(e => e.PublicId == publicId)
            .Select(e => new { e.Id, e.IsActive, HasLogin = db.Users.Any(u => u.EmployeeId == e.Id), e.Email })
            .SingleOrDefaultAsync(cancellationToken);
        return employee is null ? null : (employee.Id, employee.IsActive, employee.HasLogin, employee.Email);
    }

    public void AddUser(User user) => db.Users.Add(user);

    public void AddRole(Role role) => db.Roles.Add(role);

    private static IQueryable<UserRow> Project(IQueryable<User> users) =>
        users.Select(u => new UserRow(
            u.PublicId,
            u.Email,
            u.Employee == null
                ? null
                : new UserEmployeeRefDto(
                    u.Employee.PublicId,
                    u.Employee.EmployeeCode,
                    u.Employee.FirstName + " " + u.Employee.LastName,
                    u.Employee.Department.Name,
                    u.Employee.IsActive),
            u.UserRoles.OrderBy(ur => ur.Role.Name).Select(ur => new UserRoleRefDto(ur.Role.PublicId, ur.Role.Name)).ToList(),
            u.IsActive,
            u.LockoutEndUtc,
            u.MustChangePassword,
            u.LastLoginUtc,
            u.CreatedAt));

    private UserAccountDto ToDto(UserRow row)
    {
        var lockedOut = row.LockoutEndUtc > timeProvider.GetUtcNow().UtcDateTime;
        return new UserAccountDto(
            row.PublicId, row.Email, row.Employee, row.Roles, row.IsActive, lockedOut,
            lockedOut ? row.LockoutEndUtc : null, row.MustChangePassword, row.LastLoginUtc, row.CreatedAt);
    }

    private sealed record UserRow(
        Guid PublicId,
        string Email,
        UserEmployeeRefDto? Employee,
        List<UserRoleRefDto> Roles,
        bool IsActive,
        DateTime? LockoutEndUtc,
        bool MustChangePassword,
        DateTime? LastLoginUtc,
        DateTime CreatedAt);
}
