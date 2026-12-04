using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Capture;
using Attendance.Domain.Capture;
using Attendance.Domain.Identity;
using Attendance.Domain.Processing;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Capture;

/// <summary>
/// Device imports (FR-3.3): CSV and JSON exports, idempotency through the filtered unique index on
/// (EmployeeId, ExternalRef), row-level errors, file checks (spec §2.6) and data scoping (FR-8.3).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PunchImportApiTests(AttendanceApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Importing_the_same_file_twice_creates_no_duplicates()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        var salma = await api.CreateEmployeeAsync(org);
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var csv = $"""
            EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef
            {rafiq.EmployeeCode},2026-11-25 08:52:10,In,GATE-1,500001
            {salma.EmployeeCode},2026-11-25 08:57:45,In,GATE-1,500002
            {rafiq.EmployeeCode},2026-11-25 18:03:02,Out,GATE-1,500003
            {salma.EmployeeCode},2026-11-25 17:59:30,O,GATE-1,500004
            """;

        var first = await (await admin.ImportPunchesAsync("gate-1-2026-11-25.csv", csv)).ReadAsync<PunchImportResult>();
        var countAfterFirst = await api.CountPunchesAsync(rafiq, salma);

        var second = await (await admin.ImportPunchesAsync("gate-1-2026-11-25.csv", csv)).ReadAsync<PunchImportResult>();
        var countAfterSecond = await api.CountPunchesAsync(rafiq, salma);

        first.Should().BeEquivalentTo(new { TotalRows = 4, Imported = 4, Duplicates = 0, Failed = 0, Errors = Array.Empty<PunchImportError>(), DryRun = false });
        countAfterFirst.Should().Be(4);

        second.Imported.Should().Be(0);
        second.Duplicates.Should().Be(4);
        second.Failed.Should().Be(0);
        countAfterSecond.Should().Be(countAfterFirst, "re-importing the same file must create zero duplicates (FR-3.3)");
    }

    [Fact]
    public async Task Imported_punches_keep_the_device_time_as_Dhaka_time_and_their_device_reference()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        using var admin = await api.SignInAsync(SystemRoles.Admin);

        await (await admin.ImportPunchesAsync("export.csv", $"""
            EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef
            {rafiq.EmployeeCode.ToLowerInvariant()},2026-11-25 08:52:10,In,GATE-1,500001
            {rafiq.EmployeeCode},2026-11-25T12:03:02Z,,GATE-1,500002
            """)).ReadAsync<PunchImportResult>();

        var punches = await api.QueryDbAsync(db => db.PunchLogs.AsNoTracking()
            .Where(p => p.EmployeeId == rafiq.Id).OrderBy(p => p.PunchTimeUtc).ToListAsync(Ct));
        punches.Should().HaveCount(2);

        punches[0].PunchTimeLocal.Should().Be(new DateTime(2026, 11, 25, 8, 52, 10));
        punches[0].PunchTimeUtc.Should().Be(new DateTime(2026, 11, 25, 2, 52, 10, DateTimeKind.Utc));
        punches[0].PunchType.Should().Be(PunchType.In);
        punches[0].Source.Should().Be(PunchSource.Import);
        punches[0].DeviceId.Should().Be("GATE-1");
        punches[0].ExternalRef.Should().Be("GATE-1:500001");
        punches[0].IsWithinGeofence.Should().BeNull();

        // An instant with an offset is converted; a blank type is Unknown.
        punches[1].PunchTimeLocal.Should().Be(new DateTime(2026, 11, 25, 18, 3, 2));
        punches[1].PunchType.Should().Be(PunchType.Unknown);
    }

    [Fact]
    public async Task An_overlapping_export_adds_only_the_new_punches()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);
        string Row(int n, string time) => $"{rafiq.EmployeeCode},{time},,GATE-1,{n}";

        await (await hr.ImportPunchesAsync("a.csv", $"EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef\n{Row(1, "2026-11-24 08:55")}\n{Row(2, "2026-11-24 18:01")}"))
            .ReadAsync<PunchImportResult>();
        var overlap = await (await hr.ImportPunchesAsync(
            "b.csv", $"EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef\n{Row(2, "2026-11-24 18:01")}\n{Row(3, "2026-11-25 08:49")}\n{Row(3, "2026-11-25 08:49")}"))
            .ReadAsync<PunchImportResult>();

        overlap.Imported.Should().Be(1);
        overlap.Duplicates.Should().Be(2, "one row was stored before and one is repeated in the file");
        (await api.CountPunchesAsync(rafiq)).Should().Be(3);
    }

    [Fact]
    public async Task The_same_record_id_on_two_devices_is_two_punches()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        using var admin = await api.SignInAsync(SystemRoles.Admin);

        var result = await (await admin.ImportPunchesAsync("both-gates.csv", $"""
            EmployeeCode,PunchTime,DeviceId,ExternalRef
            {rafiq.EmployeeCode},2026-11-25 08:52,GATE-1,1001
            {rafiq.EmployeeCode},2026-11-25 13:02,CANTEEN,1001
            """)).ReadAsync<PunchImportResult>();

        result.Imported.Should().Be(2);
        (await api.QueryDbAsync(db => db.PunchLogs.Where(p => p.EmployeeId == rafiq.Id).Select(p => p.ExternalRef).ToListAsync(Ct)))
            .Should().BeEquivalentTo("GATE-1:1001", "CANTEEN:1001");
    }

    [Fact]
    public async Task A_JSON_export_imports_the_same_way_and_is_idempotent_too()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var json = $$"""
            { "punches": [
              { "employeeCode": "{{rafiq.EmployeeCode}}", "punchTime": "2026-11-25T08:52:10", "punchType": "In", "deviceId": "GATE-1", "externalRef": 700001 },
              { "employeeCode": "{{rafiq.EmployeeCode}}", "punchTime": "2026-11-25T18:01:00", "punchType": "Out", "deviceId": "GATE-1", "externalRef": 700002 }
            ] }
            """;

        var first = await (await admin.ImportPunchesAsync("gate-1.json", json)).ReadAsync<PunchImportResult>();
        var second = await (await admin.ImportPunchesAsync("gate-1.json", json)).ReadAsync<PunchImportResult>();

        first.Imported.Should().Be(2);
        second.Imported.Should().Be(0);
        second.Duplicates.Should().Be(2);
        (await api.CountPunchesAsync(rafiq)).Should().Be(2);
    }

    [Fact]
    public async Task Invalid_rows_are_reported_and_valid_rows_still_import()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org, joiningDate: new DateOnly(2025, 1, 1));
        var leaver = await api.CreateEmployeeAsync(org, isActive: false);
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var future = DateTime.UtcNow.AddHours(6 + 2).ToString("yyyy-MM-dd HH:mm:ss");

        var result = await (await admin.ImportPunchesAsync("mixed.csv", $"""
            EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef
            {rafiq.EmployeeCode},2026-11-25 08:52,In,GATE-1,1
            NOBODY-HERE,2026-11-25 08:53,In,GATE-1,2
            {rafiq.EmployeeCode},25 Nov 2026,In,GATE-1,3
            {rafiq.EmployeeCode},{future},In,GATE-1,4
            {rafiq.EmployeeCode},2024-12-31 09:00,In,GATE-1,5
            {rafiq.EmployeeCode},2026-11-25 09:00,Sideways,GATE-1,6
            {rafiq.EmployeeCode},2026-11-25 09:00,In,GATE-1,
            {leaver.EmployeeCode},2026-06-30 09:00,In,GATE-1,8
            {leaver.EmployeeCode},2026-07-01 09:00,In,GATE-1,9
            """)).ReadAsync<PunchImportResult>();

        result.TotalRows.Should().Be(9);
        result.Imported.Should().Be(2, "Rafiq's first punch, and the leaver's punch on their last day");
        result.Failed.Should().Be(7);
        result.Errors.Select(e => (e.RowNumber, e.Column)).Should().Equal(
            (3, "EmployeeCode"),
            (4, "PunchTime"),
            (5, "PunchTime"),
            (6, "PunchTime"),
            (7, "PunchType"),
            (8, "ExternalRef"),
            (10, "PunchTime"));
        result.Errors.Single(e => e.RowNumber == 5).Message.Should().Contain("future");
        result.Errors.Single(e => e.RowNumber == 6).Message.Should().Contain("before the employee joined");
        result.Errors.Single(e => e.RowNumber == 10).Message.Should().Contain("separation date");
    }

    [Fact]
    public async Task Imported_dates_are_queued_for_recalculation_from_the_day_before_for_night_shifts()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        var csv = $"""
            EmployeeCode,PunchTime,ExternalRef
            {rafiq.EmployeeCode},2026-11-20 05:58,1
            {rafiq.EmployeeCode},2026-11-22 18:00,2
            """;

        await (await admin.ImportPunchesAsync("night.csv", csv)).ReadAsync<PunchImportResult>();
        await (await admin.ImportPunchesAsync("night.csv", csv)).ReadAsync<PunchImportResult>();

        api.Recalculations.For(rafiq).Should().ContainSingle("the second import changed nothing").Which
            .Should().Match<AttendanceRecalculationRequested>(r =>
                r.From == new DateOnly(2026, 11, 19) && r.To == new DateOnly(2026, 11, 22) && r.Reason == RecalculationReason.PunchesImported);
    }

    [Fact]
    public async Task An_import_only_reaches_employees_in_the_callers_scope()
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org);
        var report = await api.CreateEmployeeAsync(org, manager);
        var stranger = await api.CreateEmployeeAsync(org);
        var role = await api.CreateRoleAsync(Permissions.Attendance.Import);
        using var session = await api.SignInAsync(role, manager);

        var result = await (await session.ImportPunchesAsync("team.csv", $"""
            EmployeeCode,PunchTime,ExternalRef
            {report.EmployeeCode},2026-11-25 08:52,1
            {stranger.EmployeeCode},2026-11-25 08:53,2
            """)).ReadAsync<PunchImportResult>();

        result.Imported.Should().Be(1);
        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("No employee has the code");
        (await api.CountPunchesAsync(stranger)).Should().Be(0);
    }

    [Fact]
    public async Task Importing_needs_the_import_permission()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var manager = await api.SignInAsync(SystemRoles.Manager, employee);

        (await manager.ImportPunchesAsync("x.csv", "EmployeeCode,PunchTime,ExternalRef\n")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("punches.txt", "text/plain", "EmployeeCode,PunchTime,ExternalRef\n", "file")]
    [InlineData("punches.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "x", "file")]
    [InlineData("punches.csv", "application/pdf", "EmployeeCode,PunchTime,ExternalRef\n", "file")]
    [InlineData("punches.json", "application/vnd.ms-excel", "[]", "file")]
    public async Task Only_csv_and_json_files_with_matching_content_types_are_accepted(string fileName, string contentType, string content, string field)
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);

        (await (await admin.ImportPunchesAsync(fileName, content, contentType)).ReadValidationErrorKeysAsync()).Should().Contain(field);
    }

    [Fact]
    public async Task A_file_that_cant_be_read_is_refused_as_a_whole()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);

        var missingColumn = await admin.ImportPunchesAsync("punches.csv", "EmployeeCode,PunchTime\nNW-1,2026-11-25 08:00\n");
        var binary = await admin.PostFileAsync("/api/punches/import", [0x50, 0x4B, 0x03, 0x04, 0x00, 0x00], "punches.csv", "text/csv");

        (await missingColumn.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("punch_import.invalid_file");
        (await binary.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("punch_import.invalid_file");
    }
}
