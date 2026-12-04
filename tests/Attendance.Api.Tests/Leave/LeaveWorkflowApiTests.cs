using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Leave;
using Attendance.Application.Organization;
using Attendance.Domain.Leave;
using Attendance.Domain.Processing;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Leave;

/// <summary>
/// The approval workflow (FR-6.5) with BR-09's separation of duties, the balance moves of BR-13, approved leave
/// on attendance (FR-6.6) and cancellation (FR-6.7).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LeaveWorkflowApiTests(AttendanceApiFactory api)
{
    private const int Year = 2037;
    private static readonly DateOnly From = new(Year, 3, 2);
    private static readonly DateOnly To = new(Year, 3, 4);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_managers_approval_takes_the_reserved_days_and_recalculates_the_dates()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);

        var approved = await (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve", new { comment = "Enjoy" }))
            .ReadAsync<LeaveApplicationDto>();

        approved.Status.Should().Be(LeaveApplicationStatus.Approved);
        approved.AwaitingLevel.Should().BeNull();
        approved.Approvals.Should().ContainSingle().Which.Should().Match<LeaveApprovalDto>(a =>
            a.ApprovalLevel == LeaveApprovalLevel.Manager
            && a.Status == LeaveApprovalDecision.Approved
            && a.Comment == "Enjoy"
            && a.Approver == new EmployeeRef(team.ManagerRecord.PublicId, team.ManagerRecord.EmployeeCode, "Nusrat Jahan"));

        var balance = await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year);
        (balance.PendingDays, balance.TakenDays, balance.AvailableDays).Should().Be((0m, 3m, 7m), "BR-13: decremented on approval");
        api.Recalculations.For(team.EmployeeRecord).Should().ContainSingle().Which.Should().Match<AttendanceRecalculationRequested>(r =>
            r.From == From && r.To == To && r.Reason == RecalculationReason.LeaveApproved);

        (await (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve")).ReadProblemCodeAsync(HttpStatusCode.Conflict))
            .Should().Be("leave.not_pending");
    }

    [Fact]
    public async Task A_manager_cant_approve_or_reject_their_own_leave_BR_09()
    {
        // Nusrat holds the Manager role (leave.approve) and applies for leave herself.
        var team = await LeaveTeam.CreateAsync(api, Year);
        await team.Hr.SetBalanceAsync(team.ManagerRecord, team.LeaveType, Year, 10);
        var own = await team.Manager.ApplyAsync(team.LeaveType, From, To);

        var approve = await team.Manager.PostAsync($"/api/leave-applications/{own.PublicId}/approve", new { comment = "Fine by me" });
        var reject = await team.Manager.PostAsync($"/api/leave-applications/{own.PublicId}/reject", new { comment = "Not fine" });

        (await approve.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("leave.self_approval");
        (await reject.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("leave.self_approval");
        var stored = await (await team.Manager.GetAsync($"/api/leave-applications/{own.PublicId}")).ReadAsync<LeaveApplicationDto>();
        stored.Status.Should().Be(LeaveApplicationStatus.Pending);
        stored.Approvals.Should().BeEmpty();
        (await team.Hr.BalanceAsync(team.ManagerRecord, team.LeaveType, Year)).PendingDays.Should().Be(3, "nothing moved");
        api.Recalculations.For(team.ManagerRecord).Should().BeEmpty();
    }

    [Fact]
    public async Task Company_wide_scope_doesnt_let_HR_approve_their_own_leave_either_BR_09()
    {
        var org = await api.CreateOrgAsync();
        var officer = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HRManager, officer);
        using var anotherHr = await api.SignInAsync(SystemRoles.HRManager);
        var leaveType = await hr.CreateLeaveTypeAsync(requiresHrApproval: true);
        await anotherHr.SetBalanceAsync(officer, leaveType, Year, 10); // nobody sets their own balance
        var own = await hr.ApplyAsync(leaveType, From, To);

        (await (await hr.PostAsync($"/api/leave-applications/{own.PublicId}/approve")).ReadProblemCodeAsync(HttpStatusCode.Forbidden))
            .Should().Be("leave.self_approval");
    }

    [Fact]
    public async Task With_HR_approval_the_manager_approves_first_and_a_different_HR_approver_makes_it_final()
    {
        var team = await LeaveTeam.CreateAsync(api, Year, requiresHrApproval: true);
        var hrOfficerA = await api.SignInAsync(SystemRoles.HROfficer, await api.CreateEmployeeAsync(team.Org));
        var hrOfficerB = await api.SignInAsync(SystemRoles.HROfficer, await api.CreateEmployeeAsync(team.Org));
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);
        var path = $"/api/leave-applications/{application.PublicId}";

        var managerApproved = await (await team.Manager.PostAsync($"{path}/approve")).ReadAsync<LeaveApplicationDto>();
        managerApproved.Status.Should().Be(LeaveApplicationStatus.ManagerApproved);
        managerApproved.AwaitingLevel.Should().Be(LeaveApprovalLevel.Hr);
        (await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year)).PendingDays.Should().Be(3, "still reserved until HR approves");
        api.Recalculations.For(team.EmployeeRecord).Should().BeEmpty();

        (await (await team.Manager.PostAsync($"{path}/approve")).ReadProblemCodeAsync(HttpStatusCode.Forbidden))
            .Should().Be("leave.hr_approval_required");
        var hrInbox = await (await hrOfficerB.GetAsync($"/api/leave-applications?status=ManagerApproved&employeeId={team.EmployeeRecord.PublicId}"))
            .ReadAsync<PagedResult<LeaveApplicationDto>>();
        hrInbox.Items.Should().ContainSingle();

        var approved = await (await hrOfficerB.PostAsync($"{path}/approve", new { comment = "Medical OK" })).ReadAsync<LeaveApplicationDto>();
        approved.Status.Should().Be(LeaveApplicationStatus.Approved);
        approved.Approvals.Select(a => a.ApprovalLevel).Should().Equal(LeaveApprovalLevel.Manager, LeaveApprovalLevel.Hr);
        (await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year)).TakenDays.Should().Be(3);

        // HR acting at the manager level (e.g. for someone without a manager) can't also give the HR approval.
        var second = await team.Employee.ApplyAsync(team.LeaveType, From.AddDays(7), To.AddDays(7));
        (await hrOfficerA.PostAsync($"/api/leave-applications/{second.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await hrOfficerA.PostAsync($"/api/leave-applications/{second.PublicId}/approve")).ReadProblemCodeAsync(HttpStatusCode.Forbidden))
            .Should().Be("leave.same_approver");
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_gives_the_reserved_days_back()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);
        var path = $"/api/leave-applications/{application.PublicId}";

        (await (await team.Manager.PostAsync($"{path}/reject", new { comment = " " })).ReadValidationErrorKeysAsync()).Should().Contain("comment");

        var rejected = await (await team.Manager.PostAsync($"{path}/reject", new { comment = "Peak season" })).ReadAsync<LeaveApplicationDto>();

        rejected.Status.Should().Be(LeaveApplicationStatus.Rejected);
        rejected.Approvals.Single().Should().Match<LeaveApprovalDto>(a => a.Status == LeaveApprovalDecision.Rejected && a.Comment == "Peak season");
        rejected.Days.Should().HaveCount(3, "the days stay as history");
        var balance = await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year);
        (balance.PendingDays, balance.AvailableDays).Should().Be((0m, 10m));

        // The dates are free again.
        await team.Employee.ApplyAsync(team.LeaveType, From, To);
    }

    [Fact]
    public async Task Cancelling_approved_leave_needs_a_reason_restores_the_balance_and_recalculates_FR_6_7()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);
        var path = $"/api/leave-applications/{application.PublicId}";
        (await team.Manager.PostAsync($"{path}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await (await team.Employee.PostAsync($"{path}/cancel")).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
            .Should().Be("leave.cancel_reason_required");

        var cancelled = await (await team.Employee.PostAsync($"{path}/cancel", new { reason = "Trip called off" })).ReadAsync<LeaveApplicationDto>();

        cancelled.Status.Should().Be(LeaveApplicationStatus.Cancelled);
        cancelled.CancelReason.Should().Be("Trip called off");
        cancelled.CancelledAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        var balance = await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year);
        (balance.TakenDays, balance.PendingDays, balance.AvailableDays).Should().Be((0m, 0m, 10m));
        api.Recalculations.For(team.EmployeeRecord).Select(r => r.Reason)
            .Should().Equal(RecalculationReason.LeaveApproved, RecalculationReason.LeaveCancelled);

        (await (await team.Employee.PostAsync($"{path}/cancel", new { reason = "Again" })).ReadProblemCodeAsync(HttpStatusCode.Conflict))
            .Should().Be("leave.not_cancellable");
    }

    [Fact]
    public async Task Only_the_applicant_or_an_approver_in_scope_cancels()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);
        var colleague = await api.CreateEmployeeAsync(team.Org, team.ManagerRecord);
        using var colleagueSession = await api.SignInAsync(SystemRoles.Employee, colleague);

        // The colleague can't even see it; the manager, who could approve it, may cancel it.
        (await colleagueSession.PostAsync($"/api/leave-applications/{application.PublicId}/cancel")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/cancel")).ReadAsync<LeaveApplicationDto>())
            .Status.Should().Be(LeaveApplicationStatus.Cancelled);
        (await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year)).PendingDays.Should().Be(0);
    }

    [Fact]
    public async Task Approved_leave_writes_OnLeave_onto_attendance_and_cancelling_it_writes_it_back_FR_6_6()
    {
        // Past dates, so the recalculation the approval requests processes them now: Monday 12 to Wednesday
        // 14 October 2026, with a half day at the end and no punches at all.
        var from = new DateOnly(2026, 10, 12);
        var to = new DateOnly(2026, 10, 14);
        var team = await LeaveTeam.CreateAsync(api, 2026);
        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), team.EmployeeRecord);
        var application = await team.Employee.ApplyAsync(team.LeaveType, from, to, halfDayEnd: true);
        application.TotalDays.Should().Be(2.5m);

        (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
        await api.DrainBackgroundWorkAsync();

        var applicationId = await api.QueryDbAsync(db => db.LeaveApplications.Where(a => a.PublicId == application.PublicId).Select(a => a.Id).SingleAsync(Ct));
        var rows = await api.DailyRowsAsync(team.EmployeeRecord);
        rows.Select(r => (r.AttendanceDate, r.Status, r.LeaveApplicationId)).Should().Equal(
            (from, AttendanceStatus.OnLeave, applicationId),
            (from.AddDays(1), AttendanceStatus.OnLeave, applicationId),
            (to, AttendanceStatus.HalfDay, applicationId));
        rows.Should().OnlyContain(r => !r.HasAnomaly);

        (await team.Employee.PostAsync($"/api/leave-applications/{application.PublicId}/cancel", new { reason = "Came in after all" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await api.DrainBackgroundWorkAsync();

        (await api.DailyRowsAsync(team.EmployeeRecord)).Select(r => (r.Status, r.LeaveApplicationId))
            .Should().AllBeEquivalentTo((AttendanceStatus.Absent, (long?)null), "without the leave, a working day with no punch is absent (BR-01)");
    }

    [Fact]
    public async Task Approving_or_cancelling_approved_leave_in_a_locked_month_is_refused()
    {
        var team = await LeaveTeam.CreateAsync(api, 2039);
        var march = await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(2039, 3, 1), new DateOnly(2039, 3, 1));
        var april = await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(2039, 4, 4), new DateOnly(2039, 4, 4));
        (await team.Manager.PostAsync($"/api/leave-applications/{april.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);

        await api.PeriodLocks.LockAsync(2039, 3);
        await api.PeriodLocks.LockAsync(2039, 4);
        try
        {
            (await (await team.Manager.PostAsync($"/api/leave-applications/{march.PublicId}/approve")).ReadProblemCodeAsync(HttpStatusCode.Conflict))
                .Should().Be("leave.period_locked");
            (await (await team.Employee.PostAsync($"/api/leave-applications/{april.PublicId}/cancel", new { reason = "Changed" }))
                .ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("leave.period_locked");

            // Pending leave isn't on attendance yet, so it can still be withdrawn.
            (await team.Employee.PostAsync($"/api/leave-applications/{march.PublicId}/cancel")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2039, 3);
            await api.PeriodLocks.UnlockAsync(2039, 4);
        }
    }
}
