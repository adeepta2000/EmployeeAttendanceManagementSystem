using System.Diagnostics;
using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Organization;
using Attendance.Application.Processing;
using Attendance.Domain.Identity;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Security;

/// <summary>
/// Security regressions from the 2026-12-04 audit (test plan ST-10, ST-12, ST-20): SQL injection through search,
/// spreadsheet formula injection through names, and background processing runs and their arguments.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class InjectionAndJobRegressionTests(AttendanceApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SQL_injection_payloads_in_the_employee_search_are_plain_text()
    {
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);
        string[] payloads =
        [
            "' OR '1'='1",
            "'; DROP TABLE Employees;--",
            "%' OR 1=1--",
            "x' AND 1=CONVERT(int,@@version)--",
            "'; WAITFOR DELAY '0:0:5'--",
        ];

        foreach (var payload in payloads)
        {
            var watch = Stopwatch.StartNew();
            var page = await (await hr.GetAsync($"/api/employees?search={Uri.EscapeDataString(payload)}"))
                .ReadAsync<PagedResult<EmployeeSummaryDto>>();
            watch.Stop();

            page.TotalCount.Should().Be(0, $"no employee's code or name contains {payload}");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(4), "a time-based payload must not reach SQL Server as code");
        }

        (await api.QueryDbAsync(db => db.Employees.CountAsync(Ct))).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task A_name_that_looks_like_a_formula_exports_to_Excel_as_text()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org, firstName: "=HYPERLINK(\"http://evil.example\",\"x\")", lastName: "@SUM(1+1)");
        await api.ProcessAsync(new DateOnly(2025, 10, 1), new DateOnly(2025, 10, 3), employee);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        var response = await hr.PostAsync("/api/reports/muster-roll/export", new
        {
            year = 2025, month = 10, departmentId = org.Department.PublicId, format = "Excel",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));
        var cells = workbook.Worksheets.SelectMany(sheet => sheet.CellsUsed()).ToList();
        cells.Should().NotContain(cell => cell.HasFormula, "no cell of an export is a formula");
        cells.Should().Contain(cell => cell.GetString().Contains("=HYPERLINK"), "the name is kept, as text");
    }

    [Fact]
    public async Task A_processing_run_is_invisible_to_a_processer_without_company_scope()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);
        var run = await (await hr.PostAsync("/api/attendance/processing", new
        {
            fromDate = "2025-12-01", toDate = "2025-12-01", employeeIds = new[] { employee.PublicId },
        })).ReadAsync<AttendanceProcessingQueuedDto>(HttpStatusCode.Accepted);

        var role = await api.CreateRoleAsync(Permissions.Attendance.Process, Permissions.Employee.Read);
        using var processer = await api.SignInAsync(role, await api.CreateEmployeeAsync(org));

        (await processer.GetAsync($"/api/attendance/processing/runs/{run.RunId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await processer.GetAsync("/api/attendance/processing/runs")).Content.ReadAsStringAsync(Ct))
            .Should().NotContain(run.RunId.ToString());
        await api.DrainBackgroundWorkAsync();
    }

    [Fact]
    public async Task Processing_job_arguments_come_from_the_server_not_from_the_request_body()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        var queued = await (await hr.PostAsync("/api/attendance/processing", new
        {
            fromDate = "2025-12-02",
            toDate = "2025-12-02",
            employeeIds = new[] { employee.PublicId },
            processedBy = "system",
            requestedByUserId = 1,
            runId = 1,
            reason = 99,
        })).ReadAsync<AttendanceProcessingQueuedDto>(HttpStatusCode.Accepted);
        await api.DrainBackgroundWorkAsync();

        var stored = await api.QueryDbAsync(db => db.ProcessingRuns
            .Where(r => r.PublicId == queued.RunId)
            .Select(r => new { RequestedBy = db.Users.Where(u => u.Id == r.RequestedByUserId).Select(u => u.PublicId).Single() })
            .SingleAsync(Ct));
        stored.RequestedBy.Should().Be(hr.User.PublicId, "the run is recorded as the caller's, whatever the body says");

        var row = (await api.DailyRowsAsync(employee)).Should().ContainSingle().Subject;
        row.ProcessedBy.Should().Be(hr.User.PublicId.ToString());
    }
}
