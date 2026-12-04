using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Capture;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;

namespace Attendance.Api.Tests.Capture;

/// <summary>Screen 34's preview: a dry run checks everything a real import does and stores nothing.</summary>
[Collection(ApiCollection.Name)]
public sealed class PunchImportPreviewApiTests(AttendanceApiFactory api)
{
    [Fact]
    public async Task A_dry_run_previews_the_import_and_stores_nothing_then_the_same_file_commits()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org, firstName: "Rafiq", lastName: "Islam");
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);
        var file = $"""
            EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef
            {rafiq.EmployeeCode},2026-10-12 08:55:00,In,D1,1
            {rafiq.EmployeeCode},2026-10-12 18:05:00,Out,D1,2
            {rafiq.EmployeeCode},2026-10-12 18:05:00,Out,D1,2
            NOBODY,2026-10-12 09:00:00,In,D1,3
            """;

        var preview = await (await hr.PostFileAsync("/api/punches/import?dryRun=true", System.Text.Encoding.UTF8.GetBytes(file), "device.csv", "text/csv"))
            .ReadAsync<PunchImportResult>();

        preview.DryRun.Should().BeTrue();
        (preview.TotalRows, preview.Imported, preview.Duplicates, preview.Failed, preview.Employees).Should().Be((4, 2, 1, 1, 1));
        (preview.FromDate, preview.ToDate).Should().Be((new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 12)));
        preview.Preview.Should().HaveCount(3);
        preview.Preview![0].EmployeeName.Should().Be("Rafiq Islam");
        preview.Preview[0].PunchTimeLocal.Should().Be(new DateTime(2026, 10, 12, 8, 55, 0));
        preview.Preview.Select(r => r.IsDuplicate).Should().Equal(false, false, true);
        preview.Errors.Should().ContainSingle(e => e.EmployeeCode == "NOBODY");
        (await api.CountPunchesAsync(rafiq)).Should().Be(0);

        var committed = await (await hr.ImportPunchesAsync("device.csv", file)).ReadAsync<PunchImportResult>();
        (committed.DryRun, committed.Imported, committed.Employees).Should().Be((false, 2, 1));
        (await api.CountPunchesAsync(rafiq)).Should().Be(2);

        var again = await (await hr.PostFileAsync("/api/punches/import?dryRun=true", System.Text.Encoding.UTF8.GetBytes(file), "device.csv", "text/csv"))
            .ReadAsync<PunchImportResult>();
        (again.Imported, again.Duplicates).Should().Be((0, 3));
    }
}
