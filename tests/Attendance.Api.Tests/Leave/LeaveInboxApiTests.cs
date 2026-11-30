using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Leave;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;

namespace Attendance.Api.Tests.Leave;

/// <summary>
/// The approvals inbox (screen 14): <c>awaitingMe=true</c> lists what the caller can decide now, and every
/// application waiting for a decision carries the applicant's balance after approval (§4.4).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LeaveInboxApiTests(AttendanceApiFactory api)
{
    private const int Year = 2043;
    private static readonly DateOnly From = new(Year, 3, 2);
    private static readonly DateOnly To = new(Year, 3, 4);

    private static async Task<IReadOnlyList<LeaveApplicationDto>> InboxAsync(ApiSession session) =>
        (await (await session.GetAsync("/api/leave-applications?awaitingMe=true&pageSize=200"))
            .ReadAsync<PagedResult<LeaveApplicationDto>>()).Items;

    [Fact]
    public async Task A_managers_inbox_has_their_direct_reports_pending_leave_with_the_balance_after_approval()
    {
        var team = await LeaveTeam.CreateAsync(api, Year, balanceDays: 10);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);

        var inbox = await InboxAsync(team.Manager);

        var row = inbox.Should().ContainSingle(a => a.PublicId == application.PublicId).Which;
        row.Balances.Should().Equal(new LeaveBalanceImpactDto(Year, 10, 3, 7));
        (await InboxAsync(team.Employee)).Should().BeEmpty("an employee without leave.approve has no inbox");

        await (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve")).ReadAsync<LeaveApplicationDto>();

        (await InboxAsync(team.Manager)).Should().NotContain(a => a.PublicId == application.PublicId);
        var decided = await (await team.Manager.GetAsync($"/api/leave-applications/{application.PublicId}")).ReadAsync<LeaveApplicationDto>();
        decided.Balances.Should().BeNull("only an application waiting for a decision has a balance after approval");
    }

    [Fact]
    public async Task The_inbox_leaves_out_your_own_leave_and_your_reports_reports()
    {
        var org = await api.CreateOrgAsync();
        var head = await api.CreateEmployeeAsync(org, firstName: "Head");
        var manager = await api.CreateEmployeeAsync(org, head, firstName: "Line");
        var worker = await api.CreateEmployeeAsync(org, manager, firstName: "Worker");
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var leaveType = await hr.CreateLeaveTypeAsync();
        foreach (var employee in new[] { manager, worker })
        {
            await hr.SetBalanceAsync(employee, leaveType, Year, 10);
        }

        using var headSession = await api.SignInAsync(SystemRoles.Manager, head);
        using var managerSession = await api.SignInAsync(SystemRoles.Manager, manager);
        using var workerSession = await api.SignInAsync(SystemRoles.Employee, worker);
        var managers = await managerSession.ApplyAsync(leaveType, From, To);
        var workers = await workerSession.ApplyAsync(leaveType, From, To);

        (await InboxAsync(managerSession)).Select(a => a.PublicId).Should().Equal(workers.PublicId);
        (await InboxAsync(headSession)).Select(a => a.PublicId).Should().Equal(
            [managers.PublicId], "the worker's leave is their own manager's to decide, though the head may see it");
    }

    [Fact]
    public async Task HR_gets_manager_approved_leave_unless_they_approved_it_as_the_manager()
    {
        var org = await api.CreateOrgAsync();
        var hrRecord = await api.CreateEmployeeAsync(org, firstName: "Hr");
        var otherHrRecord = await api.CreateEmployeeAsync(org, firstName: "OtherHr");
        var worker = await api.CreateEmployeeAsync(org, hrRecord, firstName: "Worker");
        using var hr = await api.SignInAsync(SystemRoles.HRManager, hrRecord);
        using var otherHr = await api.SignInAsync(SystemRoles.HRManager, otherHrRecord);
        var leaveType = await hr.CreateLeaveTypeAsync(requiresHrApproval: true);
        await hr.SetBalanceAsync(worker, leaveType, Year, 10);
        using var workerSession = await api.SignInAsync(SystemRoles.Employee, worker);
        var application = await workerSession.ApplyAsync(leaveType, From, To);

        (await InboxAsync(hr)).Should().Contain(a => a.PublicId == application.PublicId, "she is the worker's manager");
        (await InboxAsync(otherHr)).Should().NotContain(a => a.PublicId == application.PublicId, "the worker has an active manager");

        (await hr.PostAsync($"/api/leave-applications/{application.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await InboxAsync(hr)).Should().NotContain(a => a.PublicId == application.PublicId, "she approved the first level");
        var row = (await InboxAsync(otherHr)).Should().ContainSingle(a => a.PublicId == application.PublicId).Which;
        row.Balances.Should().Equal(new LeaveBalanceImpactDto(Year, 10, 3, 7));
    }

    [Fact]
    public async Task HR_gets_pending_leave_of_employees_without_a_manager()
    {
        var org = await api.CreateOrgAsync();
        var hrRecord = await api.CreateEmployeeAsync(org, firstName: "Hr");
        var loner = await api.CreateEmployeeAsync(org, firstName: "Loner");
        using var hr = await api.SignInAsync(SystemRoles.HRManager, hrRecord);
        var leaveType = await hr.CreateLeaveTypeAsync();
        await hr.SetBalanceAsync(loner, leaveType, Year, 10);
        using var lonerSession = await api.SignInAsync(SystemRoles.Employee, loner);
        var application = await lonerSession.ApplyAsync(leaveType, From, To);

        (await InboxAsync(hr)).Should().Contain(a => a.PublicId == application.PublicId);
    }
}
