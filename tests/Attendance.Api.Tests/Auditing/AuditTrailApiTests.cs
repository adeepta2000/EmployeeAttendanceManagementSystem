using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Auditing;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Auditing;

/// <summary>
/// The audit trail (FR-12): every change is captured by the SaveChanges interceptor with its old and new values, keyed
/// by public keys only, with secrets and personal values redacted, and readable only with <c>audit.read</c> (FR-12.2).
/// Leave dates are in 2045.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AuditTrailApiTests(AttendanceApiFactory api)
{
    private const int Year = 2045;
    private static readonly DateOnly From = new(Year, 3, 6);
    private static readonly DateOnly To = new(Year, 3, 7);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_leave_application_is_audited_on_submit_and_on_approval_without_any_handler_asking()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);
        await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve");

        var entries = await AuditAsync(team.Hr, $"entityName=LeaveApplication&entityId={application.PublicId}");

        entries.Select(e => e.Action).Should().Equal("Update", "Create");
        var created = entries[1];
        created.UserId.Should().Be(team.Employee.User.PublicId.ToString());
        created.UserName.Should().Be(team.Employee.User.Email);
        created.IpAddress.Should().NotBeNullOrEmpty();
        created.CorrelationId.Should().NotBeNullOrEmpty();
        created.OldValues.Should().BeNull();
        var values = created.NewValues!.Value;
        values.GetProperty("employeeId").GetString().Should().Be(team.EmployeeRecord.PublicId.ToString(), "a reference is its public key");
        values.GetProperty("leaveTypeId").GetString().Should().Be(team.LeaveType.PublicId.ToString());
        values.GetProperty("status").GetString().Should().Be("Pending");
        values.TryGetProperty("id", out _).Should().BeFalse("internal keys never leave the server");

        var approved = entries[0];
        approved.UserId.Should().Be(team.Manager.User.PublicId.ToString());
        approved.OldValues!.Value.GetProperty("status").GetString().Should().Be("Pending");
        approved.NewValues!.Value.GetProperty("status").GetString().Should().Be("Approved");
        approved.NewValues!.Value.EnumerateObject().Select(p => p.Name).Should().NotContain("reason", "only what changed is recorded");

        // The rest of the same save is on the trail too: the reserved days moving to taken (BR-13) and the approval row.
        (await AuditAsync(team.Hr, "entityName=LeaveBalance&action=Update"))
            .Should().Contain(e => e.CorrelationId == approved.CorrelationId);
        (await AuditAsync(team.Hr, $"entityName=LeaveApproval&entityId={application.PublicId}"))
            .Should().ContainSingle(e => e.Action == "Create" && e.CorrelationId == approved.CorrelationId);
    }

    [Fact]
    public async Task Personal_values_are_masked_and_dates_of_birth_never_recorded()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org, firstName: "Rafiq", lastName: "Islam");

        await api.QueryDbAsync(async db =>
        {
            var row = await db.Employees.SingleAsync(e => e.Id == employee.Id, Ct);
            row.Email = "rafiq.islam@nordwin.example";
            row.Phone = "+8801700000045";
            row.DateOfBirth = new DateOnly(1991, 2, 3);
            return await db.SaveChangesAsync(Ct);
        });

        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var entries = await AuditAsync(hr, $"entityName=Employee&entityId={employee.PublicId}");

        var created = entries.Single(e => e.Action == "Create");
        created.UserId.Should().Be("system");
        created.NewValues!.Value.GetProperty("dateOfBirth").GetString().Should().Be("[redacted]");

        var update = entries.Single(e => e.Action == "Update");
        var after = update.NewValues!.Value;
        after.GetProperty("email").GetString().Should().Be("r***@nordwin.example");
        after.GetProperty("phone").GetString().Should().Be("***45");
        after.GetProperty("dateOfBirth").GetString().Should().Be("[redacted]");
        update.OldValues!.Value.GetProperty("dateOfBirth").GetString().Should().Be("[redacted]");

        var raw = await RawAuditJsonAsync(employee.PublicId.ToString());
        raw.Should().NotContain("rafiq.islam@").And.NotContain("1991-02-03").And.NotContain("1990-05-17").And.NotContain("01700000045");
    }

    [Fact]
    public async Task A_password_change_is_audited_without_the_hash_and_tokens_are_never_audited()
    {
        var user = await api.CreateUserAsync(SystemRoles.Employee);
        using var client = api.CreateApiClient();
        var tokens = await client.SignInAsync(user);

        (await client.ChangePasswordAsync(tokens.AccessToken, AttendanceApiFactory.Password, "A-brand-new-passphrase-42"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var stored = await api.QueryDbAsync(db => db.Users.AsNoTracking().Where(u => u.PublicId == user.PublicId).Select(u => u.PasswordHash).SingleAsync(Ct));
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var change = (await AuditAsync(hr, $"entityName=User&entityId={user.PublicId}&action=Update"))
            .Where(e => e.NewValues is { } values && values.TryGetProperty("passwordHash", out _))
            .Should().ContainSingle().Subject;
        change.NewValues!.Value.GetProperty("passwordHash").GetString().Should().Be("[redacted]");
        change.OldValues!.Value.GetProperty("passwordHash").GetString().Should().Be("[redacted]");

        var raw = await RawAuditJsonAsync(user.PublicId.ToString());
        raw.Should().NotContain(stored).And.NotContain("A-brand-new-passphrase-42").And.NotContain(tokens.RefreshToken);
        (await api.QueryDbAsync(db => db.AuditLogs.CountAsync(a => a.EntityName == "RefreshToken" || a.EntityName == "PasswordResetToken", Ct)))
            .Should().Be(0);
    }

    [Theory]
    [InlineData(SystemRoles.Admin, HttpStatusCode.OK)]
    [InlineData(SystemRoles.HRManager, HttpStatusCode.OK)]
    [InlineData(SystemRoles.HROfficer, HttpStatusCode.Forbidden)]
    [InlineData(SystemRoles.Manager, HttpStatusCode.Forbidden)]
    [InlineData(SystemRoles.Employee, HttpStatusCode.Forbidden)]
    public async Task Only_Admin_and_HR_managers_read_the_trail_FR_12_2(string role, HttpStatusCode expected)
    {
        using var session = await api.SignInAsync(role);

        (await session.GetAsync("/api/audit-logs?pageSize=1")).StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task The_page_size_is_capped()
    {
        using var hr = await api.SignInAsync(SystemRoles.HRManager);

        (await (await hr.GetAsync("/api/audit-logs?pageSize=201")).ReadValidationErrorKeysAsync()).Should().Contain("pageSize");
    }

    [Fact]
    public async Task There_is_no_way_to_change_the_trail_through_the_API()
    {
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var any = (await AuditAsync(hr, "pageSize=1"))[0];
        var path = $"/api/audit-logs/{any.EntityId}";

        (await hr.PutAsync(path, new { action = "Tampered" })).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await hr.DeleteAsync(path)).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await hr.DeleteAsync("/api/audit-logs")).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task Set_based_roster_assignments_and_resets_are_audited_per_employee_in_the_same_transaction()
    {
        // The roster's assign and clear run as SQL batches the interceptor can't see, so the repository records them.
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        var salma = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var shift = await hr.CreateShiftAsync();
        var from = new DateOnly(Year, 4, 2);

        (await hr.PostAsync("/api/rosters/assign", new
        {
            employeeIds = new[] { rafiq.PublicId, salma.PublicId },
            fromDate = from,
            toDate = from.AddDays(2),
            shiftId = shift.PublicId,
            remarks = "Audit cover",
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await hr.PostAsync("/api/rosters/clear", new { employeeIds = new[] { rafiq.PublicId }, fromDate = from, toDate = from.AddDays(1) }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var entries = await api.QueryDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityName == "EmployeeShiftRoster" && (a.EntityId == rafiq.PublicId.ToString() || a.EntityId == salma.PublicId.ToString()))
            .OrderBy(a => a.Id)
            .ToListAsync(Ct));

        entries.Select(a => (a.EntityId, a.Action)).Should().BeEquivalentTo(
        [
            (rafiq.PublicId.ToString(), "BulkAssign"),
            (salma.PublicId.ToString(), "BulkAssign"),
            (rafiq.PublicId.ToString(), "BulkClear"),
        ]);
        entries.Should().OnlyContain(a => a.UserId != "system" && a.UserName != null && a.CorrelationId != null);

        var assigned = entries.First(a => a.EntityId == rafiq.PublicId.ToString() && a.Action == "BulkAssign").NewValues;
        assigned.Should().Contain(shift.PublicId.ToString()).And.Contain("\"created\":3").And.Contain("Audit cover");
        entries.Single(a => a.Action == "BulkClear").NewValues.Should().Contain("\"removed\":2");
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    private static async Task<IReadOnlyList<AuditLogDto>> AuditAsync(ApiSession session, string query) =>
        (await (await session.GetAsync($"/api/audit-logs?{query}")).ReadAsync<PagedResult<AuditLogDto>>()).Items;

    /// <summary>The stored JSON of every entry about the record, as it is in the table.</summary>
    private Task<string> RawAuditJsonAsync(string entityId) =>
        api.QueryDbAsync(async db => string.Join('\n', await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityId == entityId)
            .Select(a => (a.OldValues ?? string.Empty) + "\n" + (a.NewValues ?? string.Empty))
            .ToListAsync(Ct)));
}
