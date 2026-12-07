using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Attendance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Security audit SA-01 (2026-12-04): permissions are now granted hold-to-grant, so the IT admin can no longer hand
    /// out HR roles and the HR manager needs <c>user.manage</c> to do it. The seeder grants it to a new HRManager role;
    /// this adds it once to a database seeded earlier, together
    /// with <c>overtime.authorize</c> (only the Manager role held it, so nobody could grant the Manager role). A grant an
    /// admin already removed (a soft-deleted row) is left removed. A fresh database has no roles yet when this runs, so it does nothing there.
    /// </summary>
    public partial class GrantUserManageToHRManager : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            Grant(migrationBuilder, "user.manage");
            Grant(migrationBuilder, "overtime.authorize");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing: grants are never hard-deleted. An admin removes it on screen 33 if it is unwanted.
        }

        private static void Grant(MigrationBuilder migrationBuilder, string code) =>
            migrationBuilder.Sql($$"""
                DECLARE @now datetime2 = SYSUTCDATETIME();
                DECLARE @roleId bigint, @rolePublicId uniqueidentifier, @permissionId bigint;

                SELECT @roleId = r.Id, @rolePublicId = r.PublicId FROM Roles r WHERE r.Name = 'HRManager' AND r.IsSystem = 1;
                SELECT @permissionId = p.Id FROM Permissions p WHERE p.Code = '{{code}}';

                IF @roleId IS NOT NULL AND @permissionId IS NOT NULL
                   AND NOT EXISTS (SELECT 1 FROM RolePermissions WHERE RoleId = @roleId AND PermissionId = @permissionId)
                BEGIN
                    INSERT INTO RolePermissions (RoleId, PermissionId, CreatedAt, CreatedBy, IsDeleted)
                    VALUES (@roleId, @permissionId, @now, 'system', 0);

                    INSERT INTO AuditLogs (EntityName, EntityId, Action, OldValues, NewValues, UserId, TimestampUtc, CreatedAt, CreatedBy)
                    VALUES ('Role', LOWER(CONVERT(nvarchar(36), @rolePublicId)), 'Permissions', NULL,
                            N'{"added":["{{code}}"],"removed":[],"reason":"Security audit SA-01: hold-to-grant"}',
                            'system', @now, @now, 'system');
                END
                """);
    }
}
