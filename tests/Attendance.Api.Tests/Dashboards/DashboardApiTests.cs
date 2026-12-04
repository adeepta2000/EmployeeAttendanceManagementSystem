using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Dashboards;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Dashboards;

/// <summary>
/// The HR and team dashboards (spec §4.4): today live from the punches, the 30-day trend, the department comparison
/// and "needs attention", each scoped like every other read (FR-8.3). Dates are relative to today, because "today"
/// is the point; each test's team is an org of its own.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DashboardApiTests(AttendanceApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_managers_team_dashboard_counts_their_reporting_tree_only()
    {
        var team = await SetUpTeamAsync();

        var dashboard = await (await team.Manager.GetAsync("/api/dashboards/team")).ReadAsync<DashboardDto>();

        dashboard.Kind.Should().Be(DashboardKind.Team);
        dashboard.Date.Should().Be(team.Today);
        dashboard.Headcount.Should().Be(3, "the manager's three reports; not the manager, not the outsider");

        // Rafiq punched (no shift today, so not late), Mitu has no punch and no shift to be late for, Sumon is on leave.
        dashboard.Today.Should().Be(new DashboardTodayDto(Expected: 2, Present: 1, Late: 0, OnLeave: 1, Absent: 0, NotYetIn: 1, Off: 0));

        dashboard.Trend.Should().HaveCount(30);
        dashboard.Trend[0].Date.Should().Be(team.Today.AddDays(-30));
        dashboard.Trend[^1].Date.Should().Be(team.Today.AddDays(-1), "today isn't processed until tonight");
        var day = dashboard.Trend.Single(p => p.Date == team.ProcessedDate);
        (day.Present, day.Late, day.HalfDay, day.Absent, day.Employed).Should().Be((2, 1, 0, 1, 3));
        day.AttendanceRate.Should().Be(0.6667m);
        dashboard.Trend.Where(p => p.Date != team.ProcessedDate).Should().OnlyContain(p => p.Present == 0 && p.AttendanceRate == null);

        var department = dashboard.Departments.Should().ContainSingle().Subject;
        (department.DepartmentId, department.Present, department.Absent, department.AttendanceRate)
            .Should().Be((team.Org.Department.PublicId, 2, 1, 0.6667m));

        var attention = dashboard.Attention;
        (attention.PendingLeave, attention.PendingRegularizations, attention.PendingOvertime, attention.OvertimeCapBreaches)
            .Should().Be((1, 1, 0, 0));
        attention.Anomalies.Should().Be(team.AnomalyRows);
        attention.UnprocessedEmployeeDays.Should().Be(30 * 3 - 3, "every date but the processed one, for all three");
        attention.UnprocessedDates.Should().HaveCount(29).And.OnlyContain(d => d.Missing == 3);
        attention.UnprocessedDates.Should().NotContain(d => d.Date == team.ProcessedDate);
    }

    [Fact]
    public async Task The_team_dashboard_can_count_direct_reports_only()
    {
        var org = await api.CreateOrgAsync();
        var gm = await api.CreateEmployeeAsync(org, firstName: "Head", lastName: "Office");
        var lead = await api.CreateEmployeeAsync(org, gm, firstName: "Line", lastName: "Lead");
        await api.CreateEmployeeAsync(org, lead, firstName: "Floor", lastName: "Worker");
        await api.CreateEmployeeAsync(org, lead, firstName: "Floor", lastName: "Worker");
        using var session = await api.SignInAsync(SystemRoles.Manager, gm);

        (await (await session.GetAsync("/api/dashboards/team")).ReadAsync<DashboardDto>()).Headcount.Should().Be(3);
        (await (await session.GetAsync("/api/dashboards/team?directOnly=true")).ReadAsync<DashboardDto>()).Headcount.Should().Be(1);
    }

    [Fact]
    public async Task HRs_company_dashboard_has_every_department_and_needs_company_scope()
    {
        var team = await SetUpTeamAsync();
        using var hr = await api.SignInAsync(SystemRoles.HRManager);

        var dashboard = await (await hr.GetAsync("/api/dashboards/company")).ReadAsync<DashboardDto>();

        dashboard.Kind.Should().Be(DashboardKind.Company);
        dashboard.Headcount.Should().BeGreaterThanOrEqualTo(5);
        dashboard.Today.Present.Should().BeGreaterThanOrEqualTo(2, "the team's punch and the outsider's");
        dashboard.Departments.Should().Contain(d => d.DepartmentId == team.Org.Department.PublicId)
            .Which.Should().Match<DepartmentAttendanceDto>(d => d.Present == 2 && d.Absent == 1 && d.AttendanceRate == 0.6667m);
        dashboard.Departments.Select(d => d.AttendanceRate ?? 2m).Should().BeInAscendingOrder("worst attendance first");
        dashboard.Attention.PendingLeave.Should().BeGreaterThanOrEqualTo(1);

        (await team.Manager.GetAsync("/api/dashboards/company")).StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "a manager has no company-wide scope");
    }

    [Fact]
    public async Task Todays_figures_open_into_the_people_behind_them()
    {
        var team = await SetUpTeamAsync();

        async Task<List<LiveTodayEmployeeDto>> ListAsync(string filter) =>
            await (await team.Manager.GetAsync($"/api/dashboards/today?kind=Team&filter={filter}")).ReadAsync<List<LiveTodayEmployeeDto>>();

        (await ListAsync("Present")).Should().ContainSingle().Which.FullName.Should().Be("Rafiq Islam");
        (await ListAsync("OnLeave")).Should().ContainSingle().Which.FullName.Should().Be("Sumon Roy");
        (await ListAsync("NotYetIn")).Should().ContainSingle().Which.FullName.Should().Be("Mitu Das");
        (await ListAsync("Late")).Should().BeEmpty();
        (await ListAsync("Absent")).Should().BeEmpty();

        (await team.Manager.GetAsync("/api/dashboards/today?kind=Company&filter=Present")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "the company list needs company scope, like the company dashboard");

        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var everyone = await (await hr.GetAsync("/api/dashboards/today?kind=Company&filter=Present")).ReadAsync<List<LiveTodayEmployeeDto>>();
        everyone.Should().Contain(e => e.FullName == "Rafiq Islam").And.Contain(e => e.FullName == "Karim Uddin");
    }

    [Fact]
    public async Task An_employee_has_no_dashboard_of_these()
    {
        var org = await api.CreateOrgAsync();
        using var employee = await api.SignInAsync(SystemRoles.Employee, await api.CreateEmployeeAsync(org));

        (await employee.GetAsync("/api/dashboards/team")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await employee.GetAsync("/api/dashboards/company")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_manager_without_reports_gets_an_empty_dashboard_not_the_company()
    {
        var org = await api.CreateOrgAsync();
        using var manager = await api.SignInAsync(SystemRoles.Manager, await api.CreateEmployeeAsync(org));

        var dashboard = await (await manager.GetAsync("/api/dashboards/team")).ReadAsync<DashboardDto>();

        dashboard.Headcount.Should().Be(0);
        dashboard.Today.Should().Be(new DashboardTodayDto(0, 0, 0, 0, 0, 0, 0));
        dashboard.Departments.Should().BeEmpty();
        dashboard.Attention.Should().Match<DashboardAttentionDto>(a =>
            a.PendingLeave == 0 && a.PendingRegularizations == 0 && a.UnprocessedEmployeeDays == 0 && a.Anomalies == 0);
    }

    // ---- Set-up -----------------------------------------------------------------------------------------

    private sealed record Team(TestOrg Org, ApiSession Manager, DateOnly Today, DateOnly ProcessedDate, int AnomalyRows);

    /// <summary>
    /// Nusrat manages Rafiq, Mitu and Sumon; Karim works in another org. Two days ago, on a 09:00–18:00 shift, Rafiq came
    /// on time, Mitu 30 minutes late and Sumon not at all; that day is processed. Today they have no shift: Rafiq has
    /// punched, Mitu hasn't, Sumon is on approved leave; Rafiq has leave and Mitu a correction waiting for Nusrat.
    /// </summary>
    private async Task<Team> SetUpTeamAsync()
    {
        var today = BusinessTime.Today(DateTime.UtcNow);
        var processed = today.AddDays(-2);

        var org = await api.CreateOrgAsync();
        var nusrat = await api.CreateEmployeeAsync(org, firstName: "Nusrat", lastName: "Jahan");
        var rafiq = await api.CreateEmployeeAsync(org, nusrat, firstName: "Rafiq", lastName: "Islam");
        var mitu = await api.CreateEmployeeAsync(org, nusrat, firstName: "Mitu", lastName: "Das");
        var sumon = await api.CreateEmployeeAsync(org, nusrat, firstName: "Sumon", lastName: "Roy");
        var karim = await api.CreateEmployeeAsync(await api.CreateOrgAsync(), firstName: "Karim", lastName: "Uddin");
        TestEmployee[] reports = [rafiq, mitu, sumon];

        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), reports);
        await api.AddPunchesAsync(rafiq, (At(processed, 8, 55), PunchType.In), (At(processed, 18, 5), PunchType.Out));
        await api.AddPunchesAsync(mitu, (At(processed, 9, 30), PunchType.In), (At(processed, 18, 5), PunchType.Out));
        await api.ProcessAsync(processed, processed, reports);
        var ids = reports.Select(e => e.Id).ToArray();
        await api.QueryDbAsync(db => db.Employees.Where(e => ids.Contains(e.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.DefaultShiftId, (long?)null), Ct));

        // A punch a moment ago (not before midnight), for Rafiq and for the outsider.
        var nowLocal = BusinessTime.ToLocal(DateTime.UtcNow).AddSeconds(-1);
        var punchedAt = nowLocal < today.ToDateTime(TimeOnly.MinValue) ? today.ToDateTime(TimeOnly.MinValue) : nowLocal;
        await api.AddPunchesAsync(rafiq, (punchedAt, PunchType.In));
        await api.AddPunchesAsync(karim, (punchedAt, PunchType.In));

        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var leaveType = await hr.CreateLeaveTypeAsync();
        var later = today.AddDays(7);
        foreach (var year in new[] { today.Year, later.Year }.Distinct())
        {
            await hr.SetBalanceAsync(sumon, leaveType, year, 10);
            await hr.SetBalanceAsync(rafiq, leaveType, year, 10);
        }

        var manager = await api.SignInAsync(SystemRoles.Manager, nusrat);
        using (var sumonSession = await api.SignInAsync(SystemRoles.Employee, sumon))
        {
            var leave = await sumonSession.ApplyAsync(leaveType, today, today);
            (await manager.PostAsync($"/api/leave-applications/{leave.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var rafiqSession = await api.SignInAsync(SystemRoles.Employee, rafiq))
        {
            await rafiqSession.ApplyAsync(leaveType, later, later);
        }

        using (var mituSession = await api.SignInAsync(SystemRoles.Employee, mitu))
        {
            await mituSession.RaiseRegularizationAsync(processed.AddDays(-1));
        }

        // Approving Sumon's leave queued a recalculation of today; let it finish so the dashboard sees a settled state.
        await api.DrainBackgroundWorkAsync();

        var anomalies = await api.QueryDbAsync(db => db.AttendanceDaily.CountAsync(
            d => ids.Contains(d.EmployeeId) && d.HasAnomaly && d.AttendanceDate >= today.AddDays(-30) && d.AttendanceDate < today, Ct));
        return new Team(org, manager, today, processed, anomalies);
    }

    private static DateTime At(DateOnly date, int hour, int minute) => date.ToDateTime(new TimeOnly(hour, minute));
}
