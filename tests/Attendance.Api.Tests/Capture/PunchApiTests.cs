using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Capture;
using Attendance.Domain.Capture;
using Attendance.Domain.Identity;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Capture;

/// <summary>
/// Web and mobile punches (FR-3.1): timestamped by the server, never the client, stored in UTC and Dhaka
/// time; the optional geofence (FR-3.2); and data scoping with IDOR defence on the read routes (FR-8.3).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PunchApiTests(AttendanceApiFactory api)
{
    // An invented factory gate in Dhaka, and a point about 1.1 km north of it.
    private const decimal GateLatitude = 23.810300m;
    private const decimal GateLongitude = 90.412500m;
    private const decimal FarLatitude = 23.820300m;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_punch_is_timestamped_by_the_server_and_stored_in_UTC_and_Dhaka_time()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org, firstName: "Rafiq", lastName: "Islam");
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        var before = DateTime.UtcNow;
        var response = await session.PostAsync("/api/punches", new { punchType = "In", source = "Mobile" });
        var after = DateTime.UtcNow;

        var punch = await response.ReadAsync<PunchDto>(HttpStatusCode.Created);
        response.Headers.Location!.AbsolutePath.Should().Be($"/api/punches/{punch.PublicId}");
        punch.Employee.PublicId.Should().Be(employee.PublicId);
        punch.PunchType.Should().Be(PunchType.In);
        punch.Source.Should().Be(PunchSource.Mobile);
        punch.IsWithinGeofence.Should().BeNull("the work location has no geofence");
        punch.PunchTimeUtc.Should().BeOnOrAfter(before.AddSeconds(-1)).And.BeOnOrBefore(after.AddSeconds(1));
        punch.PunchTimeLocal.Should().Be(punch.PunchTimeUtc.AddHours(6).ToUnspecified());

        var stored = await api.QueryDbAsync(db => db.PunchLogs.AsNoTracking().SingleAsync(p => p.PublicId == punch.PublicId, Ct));
        stored.PunchTimeUtc.Should().Be(punch.PunchTimeUtc);
        stored.PunchTimeLocal.Should().Be(punch.PunchTimeLocal);
        stored.IpAddress.Should().NotBeNullOrEmpty();
        stored.ExternalRef.Should().BeNull();
        stored.CreatedBy.Should().Be(session.User.PublicId.ToString());
    }

    [Fact]
    public async Task A_time_sent_by_the_client_is_ignored()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        // FR-3.1: there is no time field; anything the client sends as one has no effect.
        var punch = await (await session.PostAsync("/api/punches", new
        {
            punchType = "Out",
            source = "Web",
            punchTimeUtc = "2001-01-01T00:00:00Z",
            punchTimeLocal = "2001-01-01T06:00:00",
            createdAt = "2001-01-01T00:00:00Z",
        })).ReadAsync<PunchDto>(HttpStatusCode.Created);

        punch.PunchTimeUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        punch.PunchTimeLocal.Year.Should().NotBe(2001);
    }

    [Theory]
    [InlineData("Unknown", "Web", "punchType")]
    [InlineData("In", "Import", "source")]
    [InlineData("In", "Device", "source")]
    public async Task Only_in_and_out_punches_from_the_web_or_a_phone_are_accepted(string punchType, string source, string field)
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        var response = await session.PostAsync("/api/punches", new { punchType, source });

        (await response.ReadValidationErrorKeysAsync()).Should().Contain(field);
        (await api.CountPunchesAsync(employee)).Should().Be(0);
    }

    [Fact]
    public async Task Coordinates_come_in_pairs_on_the_globe()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        (await (await session.PostAsync("/api/punches", new { punchType = "In", source = "Web", latitude = GateLatitude }))
            .ReadValidationErrorKeysAsync()).Should().Contain("longitude");
        (await (await session.PostAsync("/api/punches", new { punchType = "In", source = "Web", latitude = 91m, longitude = 0m }))
            .ReadValidationErrorKeysAsync()).Should().Contain("latitude");
    }

    [Fact]
    public async Task At_a_geofenced_work_location_a_punch_inside_the_radius_is_accepted_and_marked()
    {
        var org = await api.CreateOrgAsync();
        await api.SetGeofenceAsync(org, GateLatitude, GateLongitude, radiusMeters: 150);
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        // About 111 m north of the gate.
        var punch = await session.PunchAsync("In", latitude: 23.811300m, longitude: GateLongitude);

        punch.IsWithinGeofence.Should().BeTrue();
        var stored = await api.QueryDbAsync(db => db.PunchLogs.AsNoTracking().SingleAsync(p => p.PublicId == punch.PublicId, Ct));
        stored.Latitude.Should().Be(23.811300m);
        stored.Longitude.Should().Be(GateLongitude);
    }

    [Fact]
    public async Task At_a_geofenced_work_location_a_punch_outside_the_radius_or_without_a_location_is_refused()
    {
        var org = await api.CreateOrgAsync();
        await api.SetGeofenceAsync(org, GateLatitude, GateLongitude, radiusMeters: 150);
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        var outside = await session.PostAsync("/api/punches", new { punchType = "In", source = "Mobile", latitude = FarLatitude, longitude = GateLongitude });
        var withoutLocation = await session.PostAsync("/api/punches", new { punchType = "In", source = "Web" });

        (await outside.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("punch.outside_geofence");
        (await withoutLocation.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("punch.location_required");
        (await api.CountPunchesAsync(employee)).Should().Be(0);
    }

    [Fact]
    public async Task Without_a_geofence_the_location_is_kept_but_not_checked()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        var punch = await session.PunchAsync("In", latitude: FarLatitude, longitude: GateLongitude);

        punch.IsWithinGeofence.Should().BeNull();
        (await api.QueryDbAsync(db => db.PunchLogs.AsNoTracking().SingleAsync(p => p.PublicId == punch.PublicId, Ct)))
            .Latitude.Should().Be(FarLatitude);
    }

    [Fact]
    public async Task An_account_without_an_employee_record_cant_punch()
    {
        var role = await api.CreateRoleAsync(Permissions.Attendance.Punch);
        using var session = await api.SignInAsync(role);

        var response = await session.PostAsync("/api/punches", new { punchType = "In", source = "Web" });

        (await response.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("punch.no_employee_record");
    }

    [Fact]
    public async Task Punching_needs_the_punch_permission()
    {
        var role = await api.CreateRoleAsync(Permissions.Employee.Read);
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(role, employee);

        (await session.PostAsync("/api/punches", new { punchType = "In", source = "Web" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Raw_punches_have_no_update_or_delete_route()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HRManager, employee);
        var punch = await hr.PunchAsync();

        (await hr.PutAsync($"/api/punches/{punch.PublicId}", new { punchType = "Out", source = "Web" }))
            .StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        (await hr.DeleteAsync($"/api/punches/{punch.PublicId}")).StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        (await api.CountPunchesAsync(employee)).Should().Be(1);
    }

    [Fact]
    public async Task A_manager_reads_the_punches_of_their_team_but_not_of_anyone_else()
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org, firstName: "Nusrat", lastName: "Jahan");
        var report = await api.CreateEmployeeAsync(org, manager);
        var stranger = await api.CreateEmployeeAsync(org);

        using var reportSession = await api.SignInAsync(SystemRoles.Employee, report);
        using var strangerSession = await api.SignInAsync(SystemRoles.Employee, stranger);
        using var managerSession = await api.SignInAsync(SystemRoles.Manager, manager);
        var reportPunch = await reportSession.PunchAsync("In");
        var strangerPunch = await strangerSession.PunchAsync("In");

        var today = DateOnly.FromDateTime(reportPunch.PunchTimeLocal);
        var list = await (await managerSession.GetAsync($"/api/punches?fromDate={today.AddDays(-1):yyyy-MM-dd}&toDate={today.AddDays(1):yyyy-MM-dd}"))
            .ReadAsync<PagedResult<PunchDto>>();

        list.Items.Select(p => p.PublicId).Should().Contain(reportPunch.PublicId).And.NotContain(strangerPunch.PublicId);
        (await managerSession.GetAsync($"/api/punches/{reportPunch.PublicId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // IDOR: a punch outside the scope is indistinguishable from one that doesn't exist.
        (await managerSession.GetAsync($"/api/punches/{strangerPunch.PublicId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await reportSession.GetAsync($"/api/punches/{strangerPunch.PublicId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await reportSession.GetAsync($"/api/punches/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var filtered = await (await managerSession.GetAsync(
            $"/api/punches?fromDate={today.AddDays(-1):yyyy-MM-dd}&toDate={today.AddDays(1):yyyy-MM-dd}&employeeId={stranger.PublicId}"))
            .ReadAsync<PagedResult<PunchDto>>();
        filtered.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task A_punch_list_covers_at_most_92_days()
    {
        using var hr = await api.SignInAsync(SystemRoles.HRManager);

        (await (await hr.GetAsync("/api/punches?fromDate=2026-01-01&toDate=2026-06-30")).ReadValidationErrorKeysAsync())
            .Should().Contain("toDate");
    }
}

internal static class DateTimeTestExtensions
{
    public static DateTime ToUnspecified(this DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
}
