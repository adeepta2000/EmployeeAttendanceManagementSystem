using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Notifications;
using Attendance.Application.Reporting.Exports;
using Attendance.Domain.Notifications;
using Attendance.Domain.Reporting;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using ClosedXML.Excel;
using FluentAssertions;

namespace Attendance.Api.Tests.Reporting;

/// <summary>
/// Exports (FR-9.7): Excel through ClosedXML, PDF through QuestPDF, and large exports as a background job that
/// notifies the requester with a download link. The test factory sets the background threshold to
/// <see cref="AttendanceApiFactory.ReportBackgroundRowThreshold"/> rows.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed partial class ReportExportApiTests(AttendanceApiFactory api)
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_muster_roll_exports_to_Excel_with_a_frozen_header_set_widths_and_number_formats()
    {
        var team = await ReportTeam.CreateAsync(api);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        var response = await hr.PostAsync("/api/reports/muster-roll/export", new
        {
            year = 2025, month = 10, departmentId = team.Org.Department.PublicId, format = "Excel",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be(Xlsx);
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().EndWith(".xlsx");

        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));
        var sheet = workbook.Worksheets.Single();
        sheet.Cell(1, 1).GetString().Should().StartWith("Nordwin Textiles Ltd.");

        // Header on row 3: frozen with the code and name columns, so the grid scrolls under them.
        sheet.SheetView.SplitRow.Should().Be(3);
        sheet.SheetView.SplitColumn.Should().Be(2);
        sheet.Cell(3, 1).GetString().Should().Be("Code");
        sheet.Cell(3, 1).Style.Font.Bold.Should().BeTrue();
        sheet.Column(2).Width.Should().Be(22);
        sheet.Column(3).Width.Should().Be(4, "a day column");
        sheet.PageSetup.PageOrientation.Should().Be(XLPageOrientation.Landscape);

        // 2 name columns + 31 days, then P, L, HD, A, LV, WO, H, Paid, Worked, OT.
        var lastColumn = 2 + 31 + 10;
        sheet.Cell(3, lastColumn - 1).GetString().Should().Be("Worked");
        var rafiqRow = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == team.Rafiq.EmployeeCode).RowNumber();
        sheet.Cell(rafiqRow, 2 + 6).GetString().Should().Be("L", "6 October");
        var worked = sheet.Cell(rafiqRow, lastColumn - 1);
        worked.Style.NumberFormat.Format.Should().Be("[h]:mm");
        // A real time value (7:40 as a fraction of a day), which ClosedXML reads back as a TimeSpan.
        worked.Value.GetUnifiedNumber().Should().BeApproximately(460 / 1440d, 1e-9);
        sheet.Cell(rafiqRow, lastColumn - 2).Style.NumberFormat.Format.Should().Be("#,##0.0#", "paid days");
        sheet.Cell(rafiqRow, lastColumn - 9).Value.GetUnifiedNumber().Should().Be(0, "P counts present days that weren't late");
    }

    [Fact]
    public async Task The_muster_roll_exports_to_a_landscape_PDF()
    {
        var team = await ReportTeam.CreateAsync(api);
        using var hr = await api.SignInAsync(SystemRoles.HRManager);

        var response = await hr.PostAsync("/api/reports/muster-roll/export", new
        {
            year = 2025, month = 10, departmentId = team.Org.Department.PublicId, format = "Pdf",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        Encoding.ASCII.GetString(bytes, 0, 5).Should().Be("%PDF-");

        var box = MediaBox().Match(Encoding.Latin1.GetString(bytes));
        box.Success.Should().BeTrue("every page declares its size");
        var width = double.Parse(box.Groups["w"].Value, CultureInfo.InvariantCulture);
        var height = double.Parse(box.Groups["h"].Value, CultureInfo.InvariantCulture);
        width.Should().BeGreaterThan(height, "the muster roll is A4 landscape");
    }

    [Fact]
    public async Task The_other_reports_export_too()
    {
        var team = await ReportTeam.CreateAsync(api);
        var department = team.Org.Department.PublicId;
        using var hr = await api.SignInAsync(SystemRoles.HRManager);

        (string Path, object Body)[] exports =
        [
            ("daily-register", new { fromDate = "2025-10-06", toDate = "2025-10-07", departmentId = department, format = "Excel" }),
            ("overtime-summary", new { year = 2025, month = 10, departmentId = department, format = "Pdf" }),
            ("late-early", new { fromDate = "2025-10-01", toDate = "2025-10-31", departmentId = department, format = "Excel" }),
            ("leave-ledger", new { year = 2025, employeeId = team.Rafiq.PublicId, format = "Pdf" }),
            ("absenteeism", new { fromDate = "2025-01-01", toDate = "2025-12-31", departmentId = department, format = "Excel" }),
        ];

        foreach (var (path, body) in exports)
        {
            var response = await hr.PostAsync($"/api/reports/{path}/export", body);
            response.StatusCode.Should().Be(HttpStatusCode.OK, $"{path}: {await response.Content.ReadAsStringAsync(Ct)}");
            (await response.Content.ReadAsByteArrayAsync(Ct)).Should().NotBeEmpty();
        }
    }

    [Fact]
    public async Task A_large_export_runs_in_the_background_and_notifies_the_requester_with_a_download_link()
    {
        // 3 employees × 20 days = 60 register rows, over the test threshold of 50.
        var org = await api.CreateOrgAsync();
        var employees = new[] { await api.CreateEmployeeAsync(org), await api.CreateEmployeeAsync(org), await api.CreateEmployeeAsync(org) };
        await api.ProcessAsync(new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 20), employees);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);
        using var otherHr = await api.SignInAsync(SystemRoles.HROfficer);

        var response = await hr.PostAsync("/api/reports/daily-register/export", new
        {
            fromDate = "2025-12-01", toDate = "2025-12-20", departmentId = org.Department.PublicId, format = "Excel",
        });

        var queued = await response.ReadAsync<ReportExportDto>(HttpStatusCode.Accepted);
        response.Headers.Location!.ToString().Should().Be($"/api/report-exports/{queued.Id}");
        queued.Should().BeEquivalentTo(new { Report = ReportKind.DailyRegister, Format = ReportFormat.Excel, RowCount = 60 });
        queued.Status.Should().BeOneOf(ReportExportStatus.Queued, ReportExportStatus.Running, ReportExportStatus.Succeeded);

        await api.DrainBackgroundWorkAsync();

        var done = await (await hr.GetAsync($"/api/report-exports/{queued.Id}")).ReadAsync<ReportExportDto>();
        done.Status.Should().Be(ReportExportStatus.Succeeded, done.Failure);
        done.FileName.Should().EndWith(".xlsx");
        done.DownloadPath.Should().Be($"/api/report-exports/{queued.Id}/download");

        var notifications = await (await hr.GetAsync("/api/notifications?unreadOnly=true")).ReadAsync<NotificationListDto>();
        var ready = notifications.Notifications.Items.Should().ContainSingle(n => n.Type == NotificationType.ExportReady).Subject;
        ready.LinkUrl.Should().Be($"/api/backend/report-exports/{queued.Id}/download", "the link goes through the client's BFF");
        notifications.UnreadCount.Should().BeGreaterThanOrEqualTo(1);

        var download = await hr.GetAsync(done.DownloadPath!);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        download.Content.Headers.ContentType!.MediaType.Should().Be(Xlsx);
        using (var workbook = new XLWorkbook(new MemoryStream(await download.Content.ReadAsByteArrayAsync(Ct))))
        {
            // Title, criteria, header, 60 rows, totals.
            workbook.Worksheets.Single().Cell(3 + 60 + 1, 1).GetString().Should().Be("Total");
        }

        // Only the requester sees the export or its notification.
        (await otherHr.GetAsync($"/api/report-exports/{queued.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await otherHr.GetAsync(done.DownloadPath!)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await otherHr.PostAsync($"/api/notifications/{ready.Id}/read")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var read = await (await hr.PostAsync($"/api/notifications/{ready.Id}/read")).ReadAsync<NotificationDto>();
        read.IsRead.Should().BeTrue();
        var mine = await (await hr.GetAsync("/api/report-exports")).ReadAsync<PagedResult<ReportExportDto>>();
        mine.Items.Should().ContainSingle().Which.Id.Should().Be(queued.Id);
    }

    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+(?<w>[\d.]+)\s+(?<h>[\d.]+)\s*\]")]
    private static partial Regex MediaBox();
}
