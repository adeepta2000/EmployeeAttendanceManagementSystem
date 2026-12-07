using System.Net;
using System.Text;
using Attendance.Api.Contracts.Organization;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Capture;
using Attendance.Application.Identity.Admin;
using Attendance.Application.Reporting.Exports;
using Attendance.Domain.Identity;
using Attendance.Domain.Organization;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Security;

/// <summary>
/// One test per finding confirmed by the 2026-12-04 security audit (IDs from the audit's vulnerability register).
/// Each asserts the <b>secure</b> behaviour. All of them were fixed the same day and now run in every build as
/// regression tests. A test for a new, still-open finding gets <c>[Fact(Skip = Open, SkipUnless =
/// nameof(RunOpenFindings))]</c>: it is skipped unless <c>ATTENDANCE_RUN_OPEN_FINDINGS=1</c> is set, which keeps CI
/// green. Delete both once the finding is fixed.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OpenFindingTests(AttendanceApiFactory api)
{
    private const string Open = "Open security finding: set ATTENDANCE_RUN_OPEN_FINDINGS=1 to run";

    public static bool RunOpenFindings => Environment.GetEnvironmentVariable("ATTENDANCE_RUN_OPEN_FINDINGS") == "1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SA_01_a_user_manager_cant_create_a_role_holding_permissions_they_cant_delegate()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);

        var response = await admin.PostAsync("/api/roles", new
        {
            name = AttendanceApiFactory.UniqueCode("ESC"),
            description = "audit SA-01",
            permissions = new[] { Permissions.Period.Unlock, Permissions.Scope.Company },
        });

        response.StatusCode.Should().BeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.BadRequest], "Admin is not a superuser (FR-10.2)");
    }

    [Fact]
    public async Task SA_03_IT_alone_cant_bind_a_login_at_any_email_to_an_employee_without_one()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var floorWorker = await api.CreateEmployeeAsync(await api.CreateOrgAsync());
        var employeeRole = (await (await admin.GetAsync("/api/roles")).ReadAsync<List<RoleDto>>()).Single(r => r.Name == SystemRoles.Employee).Id;

        var response = await admin.PostAsync("/api/users", new
        {
            email = $"someone.else.{Guid.NewGuid():N}@example.org", employeeId = floorWorker.PublicId, roleIds = new[] { employeeRole },
        });

        response.StatusCode.Should().NotBe(HttpStatusCode.Created, "the login's email isn't the employee's, and no HR holder confirmed the link");
    }

    [Fact]
    public async Task SA_04_an_access_token_stops_working_once_its_session_is_logged_out()
    {
        var user = await api.CreateUserAsync(SystemRoles.Employee);
        using var client = api.CreateApiClient();
        var tokens = await client.SignInAsync(user);

        (await client.LogoutAsync(tokens.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.GetWithTokenAsync("/api/settings", tokens.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SA_09_an_export_isnt_downloadable_after_its_requester_loses_the_scope_it_was_made_with()
    {
        var org = await api.CreateOrgAsync();
        var employees = new[] { await api.CreateEmployeeAsync(org), await api.CreateEmployeeAsync(org), await api.CreateEmployeeAsync(org) };
        await api.ProcessAsync(new DateOnly(2025, 11, 1), new DateOnly(2025, 11, 20), employees);
        var wide = await api.CreateRoleAsync(Permissions.Employee.Read, Permissions.Report.View, Permissions.Report.Export, Permissions.Scope.Company);
        var narrow = await api.CreateRoleAsync(Permissions.Employee.Read, Permissions.Report.View, Permissions.Report.Export);
        var user = await api.CreateUserAsync(wide);
        using var client = api.CreateApiClient();
        var token = (await client.SignInAsync(user)).AccessToken;
        using var requester = new ApiSession(api.CreateApiClient(), token, user);

        var queued = await (await requester.PostAsync("/api/reports/daily-register/export", new
        {
            fromDate = "2025-11-01", toDate = "2025-11-20", departmentId = org.Department.PublicId, format = "Excel",
        })).ReadAsync<ReportExportDto>(HttpStatusCode.Accepted);
        await api.DrainBackgroundWorkAsync();

        // The HR manager holds every permission of the narrow role, so may grant it (hold-to-grant, SA-01).
        using var hrManager = await api.SignInAsync(SystemRoles.HRManager);
        var narrowId = (await (await hrManager.GetAsync("/api/roles")).ReadAsync<List<RoleDto>>()).Single(r => r.Name == narrow).Id;
        (await hrManager.PutAsync($"/api/users/{user.PublicId}/roles", new { roleIds = new[] { narrowId } })).StatusCode.Should().Be(HttpStatusCode.OK);
        var narrowed = await api.CreateApiClient().SignInAsync(user);
        using var demoted = new ApiSession(api.CreateApiClient(), narrowed.AccessToken, user);

        (await demoted.GetAsync($"/api/report-exports/{queued.Id}/download")).StatusCode
            .Should().BeOneOf([HttpStatusCode.NotFound, HttpStatusCode.Forbidden], "the file holds rows outside the requester's scope now");
    }

    [Fact]
    public async Task SA_10_parallel_wrong_passwords_all_count_toward_the_lockout_and_all_get_the_generic_401()
    {
        var user = await api.CreateUserAsync(SystemRoles.Employee);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => api.CreateApiClient().LoginAsync(user.Email, "Not-The-Password-1")));

        responses.Select(r => r.StatusCode).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        (await api.QueryDbAsync(db => db.Users.Where(u => u.PublicId == user.PublicId).Select(u => u.FailedLoginCount).SingleAsync(Ct)))
            .Should().Be(4);
    }

    [Fact]
    public async Task SA_11_an_HR_officer_cant_import_punches_for_their_own_employee_code()
    {
        var self = await api.CreateEmployeeAsync(await api.CreateOrgAsync());
        using var hr = await api.SignInAsync(SystemRoles.HROfficer, self);
        var csv = new StringBuilder("EmployeeCode,PunchTime,PunchType,ExternalRef\n")
            .Append($"{self.EmployeeCode},2026-02-10 08:50,In,{Guid.NewGuid():N}\n")
            .Append($"{self.EmployeeCode},2026-02-10 21:00,Out,{Guid.NewGuid():N}\n")
            .ToString();

        var result = await (await hr.ImportPunchesAsync("own.csv", csv)).ReadAsync<PunchImportResult>();

        result.Imported.Should().Be(0, "a correction to your own attendance needs someone else's approval (BR-09, FR-3.5)");
        (await api.CountPunchesAsync(self)).Should().Be(0);
    }

    [Fact]
    public async Task SA_12_nobody_rosters_themselves_or_changes_their_own_schedule()
    {
        var self = await api.CreateEmployeeAsync(await api.CreateOrgAsync());
        using var hrManager = await api.SignInAsync(SystemRoles.HRManager);
        var shift = await hrManager.CreateShiftAsync();
        using var manager = await api.SignInAsync(SystemRoles.Manager, self);

        (await manager.PostAsync("/api/rosters/assign", new
        {
            employeeIds = new[] { self.PublicId }, fromDate = "2034-05-02", toDate = "2034-05-02", shiftId = shift.PublicId, isWeeklyOffOverride = true,
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.PutAsync($"/api/employees/{self.PublicId}/schedule", new { defaultShiftId = shift.PublicId, weeklyOffPatternId = (Guid?)null }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SA_13_an_HR_officer_cant_edit_their_own_employee_record()
    {
        var org = await api.CreateOrgAsync();
        var self = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer, self);

        var response = await hr.PutAsync($"/api/employees/{self.PublicId}", new EmployeeRequest(
            self.EmployeeCode, "Test", "Changed", new DateOnly(1990, 5, 17), Gender.Female, null, null, new DateOnly(2019, 1, 1), null,
            EmploymentType.Permanent, org.Department.PublicId, org.Designation.PublicId, org.WorkLocation.PublicId, null));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SA_14_a_leave_attachment_is_for_the_applicant_and_the_approvers_only()
    {
        var team = await LeaveTeam.CreateAsync(api, 2046, requiresAttachment: true);
        var date = new DateOnly(2046, 3, 7);
        var submitted = await (await team.Employee.SubmitLeaveAsync(
                team.LeaveType, date, date, attachment: (LeaveApi.PdfBytes, "medical certificate.pdf", "application/pdf")))
            .ReadAsync<Attendance.Application.Leave.LeaveApplicationDto>(HttpStatusCode.Created);
        using var itAdmin = await api.SignInAsync(SystemRoles.Admin);

        (await itAdmin.GetAsync($"/api/leave-applications/{submitted.PublicId}/attachment")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
