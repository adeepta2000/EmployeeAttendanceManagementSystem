using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Leave;
using Attendance.Application.Reporting;
using Attendance.Domain.Capture;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;

namespace Attendance.Api.Tests.Reporting;

/// <summary>
/// The six reports (FR-9.1 to FR-9.6), their figures and their data scoping (FR-8.3): HR sees the company, a
/// manager their reporting tree (and themselves), an employee no reports at all. October–November 2025 dates.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ReportApiTests(AttendanceApiFactory api)
{
    [Fact]
    public async Task The_daily_register_lists_every_processed_day_of_the_department_with_totals_FR_9_1()
    {
        var team = await ReportTeam.CreateAsync(api);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        var report = await (await hr.GetAsync(
            $"/api/reports/daily-register?fromDate=2025-10-06&toDate=2025-10-07&departmentId={team.Org.Department.PublicId}"))
            .ReadAsync<DailyRegisterReportDto>();

        report.Paging.TotalRows.Should().Be(6);
        report.Rows.Select(r => (r.Date, r.Employee.EmployeeCode)).Should().BeInAscendingOrder(x => x.Date);
        var rafiq = report.Rows.Single(r => r.Date == ReportTeam.Monday && r.Employee.EmployeeId == team.Rafiq.PublicId);
        rafiq.Status.Should().Be(AttendanceStatus.Present);
        rafiq.LateInMinutes.Should().Be(20);
        rafiq.WorkedMinutes.Should().Be(460);
        rafiq.FirstInLocal.Should().Be(new DateTime(2025, 10, 6, 9, 20, 0));
        rafiq.Employee.Name.Should().Be("Rafiq Islam");

        report.Totals.Should().BeEquivalentTo(new
        {
            Days = 6, Present = 2, Absent = 4, HalfDay = 0, LateDays = 1, OtMinutes = 60,
        });

        var absentOnly = await (await hr.GetAsync(
            $"/api/reports/daily-register?fromDate=2025-10-06&toDate=2025-10-07&departmentId={team.Org.Department.PublicId}&status=Absent&pageSize=2"))
            .ReadAsync<DailyRegisterReportDto>();
        absentOnly.Paging.TotalRows.Should().Be(4);
        absentOnly.Rows.Should().HaveCount(2).And.OnlyContain(r => r.Status == AttendanceStatus.Absent);
    }

    [Fact]
    public async Task The_muster_roll_is_the_employee_by_day_grid_with_totals_and_a_manager_sees_only_their_tree_FR_9_2()
    {
        var team = await ReportTeam.CreateAsync(api);
        using var manager = await team.SignInManagerAsync(api);

        // No department filter: the manager's scope alone decides who is on it (FR-8.3).
        var report = await (await manager.GetAsync("/api/reports/muster-roll?year=2025&month=10")).ReadAsync<MusterRollReportDto>();

        report.Dates.Should().HaveCount(31);
        report.Rows.Select(r => r.Employee.EmployeeId).Should().BeEquivalentTo([team.Nusrat.PublicId, team.Rafiq.PublicId, team.Salma.PublicId]);
        var rafiq = report.Rows.Single(r => r.Employee.EmployeeId == team.Rafiq.PublicId);
        rafiq.Days[5].Should().Be("L", "6 October: present but late");
        rafiq.Days[6].Should().Be("A");
        rafiq.Days[4].Should().BeNull("5 October wasn't processed");
        rafiq.Totals.Should().BeEquivalentTo(new { Present = 1, Late = 1, Absent = 1, NotProcessed = 29, Paid = 1m, WorkedMinutes = 460 });

        var salma = report.Rows.Single(r => r.Employee.EmployeeId == team.Salma.PublicId);
        salma.Days[5].Should().Be("P");
        salma.Totals.OtMinutes.Should().Be(60);

        // Another department's employees stay out even when asked for by department.
        var other = await (await manager.GetAsync($"/api/reports/muster-roll?year=2025&month=10&departmentId={team.OtherOrg.Department.PublicId}"))
            .ReadAsync<MusterRollReportDto>();
        other.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task On_the_muster_roll_half_day_leave_is_paid_only_when_the_leave_type_is_paid_BR_11()
    {
        // Monday 15 to Wednesday 17 June 2026, each a first-half leave day (back at mid-shift, 13:30).
        var monday = new DateOnly(2026, 6, 15);
        var team = await LeaveTeam.CreateAsync(api, 2026);
        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), team.EmployeeRecord);
        var unpaid = await team.Hr.CreateLeaveTypeAsync(isPaid: false);
        foreach (var date in new[] { monday, monday.AddDays(1) })
        {
            await api.AddPunchesAsync(
                team.EmployeeRecord,
                (date.ToDateTime(new TimeOnly(13, 30)), PunchType.In),
                (date.ToDateTime(new TimeOnly(18, 0)), PunchType.Out));
        }

        foreach (var (leaveType, date) in new[] { (team.LeaveType, monday), (unpaid, monday.AddDays(1)), (unpaid, monday.AddDays(2)) })
        {
            var application = await team.Employee.ApplyAsync(leaveType, date, date, halfDayEnd: true);
            (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await api.DrainBackgroundWorkAsync();
        await api.ProcessAsync(monday, monday.AddDays(2), team.EmployeeRecord);

        var report = await (await team.Hr.GetAsync($"/api/reports/muster-roll?year=2026&month=6&departmentId={team.Org.Department.PublicId}"))
            .ReadAsync<MusterRollReportDto>();

        var rafiq = report.Rows.Single(r => r.Employee.EmployeeId == team.EmployeeRecord.PublicId);
        rafiq.Days.Skip(14).Take(3).Should().Equal("P", "P", "HD");
        rafiq.Totals.Paid.Should().Be(
            1.5m,
            "paid half-day leave + afternoon = 1 (BR-11); unpaid half-day leave + afternoon = ½; unpaid half-day leave alone = 0");
    }

    [Fact]
    public async Task The_OT_summary_breaks_OT_down_by_day_type_with_the_multiplier_applied_FR_9_3()
    {
        var team = await ReportTeam.CreateAsync(api);
        using var hr = await api.SignInAsync(SystemRoles.HRManager);

        var report = await (await hr.GetAsync($"/api/reports/overtime-summary?year=2025&month=10&departmentId={team.Org.Department.PublicId}"))
            .ReadAsync<OvertimeSummaryReportDto>();

        var salma = report.Rows.Single(r => r.Employee.EmployeeId == team.Salma.PublicId);
        salma.Lines.Should().ContainSingle().Which.Should().Be(new OvertimeSummaryLineDto(DayType.Working, 1.5m, 1, 60, 90));
        salma.Should().BeEquivalentTo(new { Days = 1, RawMinutes = 60, EquivalentMinutes = 90, ApprovedEquivalentMinutes = 0, PendingDays = 1 });
        report.Totals.Should().ContainSingle().Which.EquivalentMinutes.Should().Be(90);
    }

    [Fact]
    public async Task The_late_and_early_report_lists_the_late_days_FR_9_4()
    {
        var team = await ReportTeam.CreateAsync(api);
        using var manager = await team.SignInManagerAsync(api);

        var report = await (await manager.GetAsync("/api/reports/late-early?fromDate=2025-10-01&toDate=2025-10-31&kind=Late"))
            .ReadAsync<LateEarlyReportDto>();

        var row = report.Rows.Should().ContainSingle("Karim was late too, but he isn't in Nusrat's tree").Subject;
        row.Employee.EmployeeId.Should().Be(team.Rafiq.PublicId);
        row.Should().BeEquivalentTo(new { Date = ReportTeam.Monday, LateInMinutes = 20, ShiftStart = new TimeOnly(9, 0), ShiftEnd = new TimeOnly(18, 0) });
        report.Totals.Should().Be(new LateEarlyTotalsDto(1, 1, 20, 0, 0));
    }

    [Fact]
    public async Task The_leave_ledger_shows_the_balance_and_each_application_with_a_running_balance_FR_9_5()
    {
        var team = await LeaveTeam.CreateAsync(api, 2025);
        var approved = await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(2025, 11, 3), new DateOnly(2025, 11, 4));
        (await team.Manager.PostAsync($"/api/leave-applications/{approved.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
        var pending = await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(2025, 11, 17), new DateOnly(2025, 11, 17));
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        var report = await (await hr.GetAsync($"/api/reports/leave-ledger?year=2025&employeeId={team.EmployeeRecord.PublicId}"))
            .ReadAsync<LeaveLedgerReportDto>();

        var type = report.Employees.Should().ContainSingle().Subject.Types.Should().ContainSingle().Subject;
        type.Should().BeEquivalentTo(new { Granted = 10m, Taken = 2m, Pending = 1m, Available = 7m });
        type.Entries.Select(e => (e.ApplicationId, e.Effect, e.Change, e.Running)).Should().Equal(
            (approved.PublicId, LeaveLedgerEffect.Taken, -2m, 8m),
            (pending.PublicId, LeaveLedgerEffect.Reserved, -1m, 7m));

        // A manager can't read the ledger of someone outside their tree: it isn't there (404).
        var outsider = await api.CreateEmployeeAsync(team.Org);
        (await (await team.Manager.GetAsync($"/api/reports/leave-ledger?year=2025&employeeId={outsider.PublicId}"))
            .ReadProblemCodeAsync(HttpStatusCode.NotFound)).Should().Be("report.employee_not_found");
    }

    [Fact]
    public async Task The_absenteeism_trend_gives_the_rate_per_department_and_month_FR_9_6()
    {
        var team = await ReportTeam.CreateAsync(api);
        using var hr = await api.SignInAsync(SystemRoles.HRManager);

        var report = await (await hr.GetAsync(
            $"/api/reports/absenteeism?fromDate=2025-09-01&toDate=2025-10-31&departmentId={team.Org.Department.PublicId}"))
            .ReadAsync<AbsenteeismReportDto>();

        var department = report.Departments.Should().ContainSingle().Subject;
        department.DepartmentId.Should().Be(team.Org.Department.PublicId);
        department.Months.Select(m => (m.Year, m.Month)).Should().Equal((2025, 9), (2025, 10));
        department.Months[0].ScheduledDays.Should().Be(0);
        department.Months[1].Should().Be(new AbsenteeismPointDto(2025, 10, ScheduledDays: 6, AbsentDays: 4, HalfDays: 0, LeaveDays: 0, Rate: 0.6667m));
    }

    [Fact]
    public async Task Reports_need_report_view_and_check_their_filters()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var self = await api.SignInAsync(SystemRoles.Employee, employee);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        (await self.GetAsync("/api/reports/muster-roll?year=2025&month=10")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await self.PostAsync("/api/reports/muster-roll/export", new { year = 2025, month = 10, format = "Excel" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await (await hr.GetAsync("/api/reports/daily-register?fromDate=2025-10-01&toDate=2025-11-15")).ReadValidationErrorKeysAsync())
            .Should().NotBeEmpty("the register covers at most 31 dates");
        (await (await hr.GetAsync($"/api/reports/muster-roll?year=2025&month=10&departmentId={Guid.NewGuid()}"))
            .ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("report.department_not_found");
    }
}
