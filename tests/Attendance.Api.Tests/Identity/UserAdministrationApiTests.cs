using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Auditing;
using Attendance.Application.Identity.Admin;
using Attendance.Domain.Identity;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Identity;

/// <summary>
/// Users &amp; Roles (screen 33, FR-8.1, FR-8.2): accounts are invited, never given a password; nobody changes their own
/// roles or status or widens a role they hold (separation of duties); revoking needs a reason and nothing is hard-deleted.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class UserAdministrationApiTests(AttendanceApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_admin_creates_an_account_for_an_employee_and_it_is_invited_to_choose_a_password()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var org = await api.CreateOrgAsync();
        var email = $"shirin.{Guid.NewGuid():N}@nordwin.example";
        var employee = await api.CreateEmployeeAsync(org, firstName: "Shirin", lastName: "Akter", email: email);
        var employeeRole = await RoleIdAsync(admin, SystemRoles.Employee);

        var unlinked = await (await admin.GetAsync($"/api/users/unlinked-employees?search={employee.EmployeeCode}"))
            .ReadAsync<List<UnlinkedEmployeeDto>>();
        unlinked.Should().ContainSingle(e => e.Id == employee.PublicId);

        var created = await (await admin.PostAsync("/api/users", new { email = email.ToUpperInvariant(), employeeId = employee.PublicId, roleIds = new[] { employeeRole } }))
            .ReadAsync<UserAccountDto>(HttpStatusCode.Created);

        created.Email.Should().Be(email, "emails are stored normalized");
        created.Employee!.FullName.Should().Be("Shirin Akter");
        created.Roles.Should().ContainSingle(r => r.Name == SystemRoles.Employee);
        created.IsActive.Should().BeTrue();

        await api.DrainBackgroundWorkAsync();
        var invitation = api.Emails.SentTo(email).Should().ContainSingle().Subject;
        invitation.Subject.Should().Be("Your Nordwin Attendance account");
        var token = CapturingEmailSender.ResetToken(invitation);
        (await api.CreateApiClient().ResetPasswordAsync(token, "Shirin-Chose-Th1s")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await api.CreateApiClient().LoginAsync(email, "Shirin-Chose-Th1s")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await (await admin.GetAsync($"/api/users/unlinked-employees?search={employee.EmployeeCode}")).ReadAsync<List<UnlinkedEmployeeDto>>())
            .Should().BeEmpty("the employee has a login now");
        (await (await admin.PostAsync("/api/users", new { email, roleIds = new[] { employeeRole } }))
            .ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("user.duplicate_email");
        (await (await admin.PostAsync("/api/users", new { email = $"x.{Guid.NewGuid():N}@nordwin.example", employeeId = employee.PublicId, roleIds = new[] { employeeRole } }))
            .ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("user.employee_has_login");

        var listed = await (await admin.GetAsync($"/api/users?search={employee.EmployeeCode}")).ReadAsync<PagedResult<UserAccountDto>>();
        listed.Items.Should().ContainSingle(u => u.Id == created.Id);
    }

    [Fact]
    public async Task Nobody_changes_their_own_roles_or_status()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var hrManager = await RoleIdAsync(admin, SystemRoles.HRManager);

        (await (await admin.PutAsync($"/api/users/{admin.User.PublicId}/roles", new { roleIds = new[] { hrManager } }))
            .ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("user.self_change");
        (await (await admin.PostAsync($"/api/users/{admin.User.PublicId}/deactivate", new { reason = "Testing" }))
            .ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("user.self_change");
    }

    [Fact]
    public async Task Changing_roles_soft_deletes_and_restores_the_rows_and_takes_effect_at_the_next_token()
    {
        // The HR manager grants the Manager role: IT doesn't hold its permissions (hold-to-grant, SA-01).
        using var admin = await api.SignInAsync(SystemRoles.HRManager);
        var target = await api.CreateUserAsync(SystemRoles.Employee);
        var (employee, manager) = (await RoleIdAsync(admin, SystemRoles.Employee), await RoleIdAsync(admin, SystemRoles.Manager));

        var changed = await (await admin.PutAsync($"/api/users/{target.PublicId}/roles", new { roleIds = new[] { manager } })).ReadAsync<UserAccountDto>();
        changed.Roles.Select(r => r.Name).Should().Equal(SystemRoles.Manager);
        (await PermissionsInTokenAsync(target)).Should().Contain(Permissions.Leave.Approve);

        await admin.PutAsync($"/api/users/{target.PublicId}/roles", new { roleIds = new[] { employee } });
        (await PermissionsInTokenAsync(target)).Should().NotContain(Permissions.Leave.Approve);

        var rows = await api.QueryDbAsync(db => db.UserRoles.IgnoreQueryFilters()
            .Where(ur => ur.User.PublicId == target.PublicId).Select(ur => new { ur.Role.Name, ur.IsDeleted }).ToListAsync(Ct));
        rows.Should().BeEquivalentTo([new { Name = SystemRoles.Employee, IsDeleted = false }, new { Name = SystemRoles.Manager, IsDeleted = true }],
            "the first role was restored, not inserted again, and the second soft-deleted");

        (await admin.PutAsync($"/api/users/{target.PublicId}/roles", new { roleIds = Array.Empty<Guid>() })).StatusCode
            .Should().Be(HttpStatusCode.BadRequest, "an account keeps at least one role; deactivate it instead");
    }

    [Fact]
    public async Task Deactivating_needs_a_reason_ends_the_sessions_at_once_and_is_audited()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var target = await api.CreateUserAsync(SystemRoles.Employee);
        var client = api.CreateApiClient();
        var tokens = await client.SignInAsync(target);

        (await admin.PostAsync($"/api/users/{target.PublicId}/deactivate", new { reason = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var deactivated = await (await admin.PostAsync($"/api/users/{target.PublicId}/deactivate", new { reason = "Left the company" }))
            .ReadAsync<UserAccountDto>();
        deactivated.IsActive.Should().BeFalse();

        (await client.GetWithTokenAsync("/api/notifications/unread-count", tokens.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.RefreshAsync(tokens.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var auditor = await api.SignInAsync(SystemRoles.HRManager);
        var entries = await (await auditor.GetAsync($"/api/audit-logs?entityName=User&entityId={target.PublicId}&action=Deactivate"))
            .ReadAsync<PagedResult<AuditLogDto>>();
        entries.Items.Should().ContainSingle().Which.NewValues!.Value.GetProperty("reason").GetString().Should().Be("Left the company");

        (await (await admin.PostAsync($"/api/users/{target.PublicId}/activate")).ReadAsync<UserAccountDto>()).IsActive.Should().BeTrue();
        (await api.CreateApiClient().LoginAsync(target.Email)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_permission_matrix_needs_a_reason_to_take_away_and_never_widens_a_role_you_hold()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        using var hrManager = await api.SignInAsync(SystemRoles.HRManager);
        var created = await (await hrManager.PostAsync("/api/roles", new
        {
            name = AttendanceApiFactory.UniqueCode("Payroll"),
            description = "Payroll clerks",
            permissions = new[] { Permissions.Report.View, Permissions.Report.Export },
        })).ReadAsync<RoleDto>(HttpStatusCode.Created);
        created.Permissions.Should().Equal(Permissions.Report.View, Permissions.Report.Export);

        (await (await hrManager.PutAsync($"/api/roles/{created.Id}/permissions", new { permissions = new[] { Permissions.Report.View } }))
            .ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("role.reason_required");
        var narrowed = await (await hrManager.PutAsync($"/api/roles/{created.Id}/permissions", new { permissions = new[] { Permissions.Report.View }, reason = "Exports go through HR" }))
            .ReadAsync<RoleDto>();
        narrowed.Permissions.Should().Equal(Permissions.Report.View);

        (await (await admin.PutAsync($"/api/roles/{created.Id}/permissions", new { permissions = new[] { Permissions.Report.View, Permissions.Report.Export } }))
            .ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("role.not_delegable", "IT doesn't hold report.export");
        var widened = await (await hrManager.PutAsync($"/api/roles/{created.Id}/permissions", new { permissions = new[] { Permissions.Report.View, Permissions.Report.Export } }))
            .ReadAsync<RoleDto>();
        widened.Permissions.Should().Equal(Permissions.Report.View, Permissions.Report.Export);
        var grants = await api.QueryDbAsync(db => db.RolePermissions.IgnoreQueryFilters().CountAsync(rp => rp.Role.PublicId == created.Id, Ct));
        grants.Should().Be(2, "the revoked grant was restored, not inserted again");

        (await (await hrManager.PutAsync($"/api/roles/{created.Id}/permissions", new { permissions = new[] { "made.up" } }))
            .ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("role.permission_not_found");

        var adminRole = await RoleIdAsync(admin, SystemRoles.Admin);
        var adminCodes = (await (await admin.GetAsync("/api/roles")).ReadAsync<List<RoleDto>>()).Single(r => r.Id == adminRole).Permissions;
        (await (await admin.PutAsync($"/api/roles/{adminRole}/permissions", new { permissions = adminCodes.Append(Permissions.Period.Unlock).ToArray() }))
            .ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("role.self_grant");

        (await (await admin.PutAsync($"/api/roles/{adminRole}", new { name = "Administrators", description = "x" }))
            .ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("role.system_name");
    }

    [Fact]
    public async Task User_management_needs_user_manage()
    {
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        (await hr.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await hr.GetAsync("/api/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await hr.PostAsync("/api/roles", new { name = "Sneaky", permissions = Array.Empty<string>() })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static async Task<Guid> RoleIdAsync(ApiSession admin, string name) =>
        (await (await admin.GetAsync("/api/roles")).ReadAsync<List<RoleDto>>()).Single(r => r.Name == name).Id;

    private async Task<IReadOnlyList<string>> PermissionsInTokenAsync(TestUser user)
    {
        var tokens = await api.CreateApiClient().SignInAsync(user);
        var payload = tokens.AccessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var json = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(payload));
        var claim = json.RootElement.GetProperty("permission");
        return claim.ValueKind == System.Text.Json.JsonValueKind.Array
            ? [.. claim.EnumerateArray().Select(c => c.GetString()!)]
            : [claim.GetString()!];
    }
}
