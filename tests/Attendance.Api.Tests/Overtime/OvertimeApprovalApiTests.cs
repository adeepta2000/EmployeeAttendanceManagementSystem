using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Overtime;
using Attendance.Domain.Overtime;
using Attendance.Shared.Paging;
using FluentAssertions;

namespace Attendance.Api.Tests.Overtime;

/// <summary>
/// Deciding OT records (FR-5.6) and releasing those above a cap (BR-07): approval by the manager, BR-09 for
/// managers and HR, data scoping and IDOR (FR-8.3), the override with its reason, and locked months (FR-10.1).
/// Dates are in the week of 14 September 2026; the locked-month test alone uses August 2026.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OvertimeApprovalApiTests(AttendanceApiFactory api)
{
    private static readonly DateOnly Monday = new(2026, 9, 14);
    private static readonly DateOnly Tuesday = Monday.AddDays(1);

    [Fact]
    public async Task The_manager_approves_a_reports_OT_and_it_becomes_ready_for_payroll()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var record = await RecordAsync(team, team.EmployeeRecord, Monday, 20, 0);

        var response = await team.Manager.PostAsync($"/api/overtime-records/{record.PublicId}/approve", new { comment = "Order backlog" });

        var approved = await response.ReadAsync<OvertimeRecordDto>();
        approved.Status.Should().Be(OvertimeRecordStatus.Approved);
        approved.ApprovedOtMinutes.Should().Be(90);
        approved.Approver!.PublicId.Should().Be(team.ManagerRecord.PublicId);
        approved.ApproverComment.Should().Be("Order backlog");
        approved.IsPayrollReady.Should().BeTrue();

        var again = await team.Manager.PostAsync($"/api/overtime-records/{record.PublicId}/approve");
        (await again.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime.not_pending");
    }

    [Fact]
    public async Task A_rejection_needs_a_reason()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var record = await RecordAsync(team, team.EmployeeRecord, Monday, 20, 0);

        (await (await team.Manager.PostAsync($"/api/overtime-records/{record.PublicId}/reject", new { comment = " " })).ReadValidationErrorKeysAsync())
            .Should().Contain("comment");

        var rejected = await (await team.Manager.PostAsync($"/api/overtime-records/{record.PublicId}/reject", new { comment = "Not requested" }))
            .ReadAsync<OvertimeRecordDto>();
        rejected.Status.Should().Be(OvertimeRecordStatus.Rejected);
        rejected.IsPayrollReady.Should().BeFalse();
    }

    [Fact]
    public async Task Nobody_approves_their_own_OT_even_with_company_scope_BR09()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var managersOwn = await RecordAsync(team, team.ManagerRecord, Monday, 20, 0);
        var hrsOwn = await RecordAsync(team, team.HrRecord, Monday, 20, 0);

        var byManager = await team.Manager.PostAsync($"/api/overtime-records/{managersOwn.PublicId}/approve");
        (await byManager.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("overtime.self_approval");

        var byHr = await team.Hr.PostAsync($"/api/overtime-records/{hrsOwn.PublicId}/approve");
        (await byHr.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("overtime.self_approval");

        var hrRejectsOwn = await team.Hr.PostAsync($"/api/overtime-records/{hrsOwn.PublicId}/reject", new { comment = "x" });
        (await hrRejectsOwn.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("overtime.self_approval");

        // Someone else may: HR decides the manager's OT.
        (await team.Hr.PostAsync($"/api/overtime-records/{managersOwn.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OT_outside_the_callers_scope_is_not_found_and_an_employee_cant_decide_any()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var other = await OvertimeTeam.CreateAsync(api);
        var record = await RecordAsync(team, team.EmployeeRecord, Monday, 20, 0);

        (await other.Manager.GetAsync($"/api/overtime-records/{record.PublicId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.Manager.PostAsync($"/api/overtime-records/{record.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var listed = await (await other.Manager.GetAsync($"/api/overtime-records?employeeId={team.EmployeeRecord.PublicId}"))
            .ReadAsync<PagedResult<OvertimeRecordDto>>();
        listed.Items.Should().BeEmpty();

        (await team.Employee.PostAsync($"/api/overtime-records/{record.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // The employee sees their own record.
        (await team.Employee.GetAsync($"/api/overtime-records/{record.PublicId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_record_above_the_cap_is_held_back_from_payroll_until_HR_releases_it_with_a_reason_BR07()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await team.Hr.CreateOvertimeRuleAsync(team.Org, dailyCap: 60);
        await api.WorkUntilAsync(team.EmployeeRecord, (Monday, 21, 0), (Tuesday, 19, 0));
        await api.ProcessAsync(Monday, Tuesday, team.EmployeeRecord);
        var records = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        var (flagged, withinCap) = (records[0], records[1]);

        var approved = await (await team.Manager.PostAsync($"/api/overtime-records/{flagged.PublicId}/approve")).ReadAsync<OvertimeRecordDto>();
        approved.ExceedsDailyCap.Should().BeTrue();
        approved.RawOtMinutes.Should().Be(150);
        approved.IsPayrollReady.Should().BeFalse("blocked from the payroll export until HR overrides it");

        var awaiting = await (await team.Hr.GetAsync($"/api/overtime-records?employeeId={team.EmployeeRecord.PublicId}&awaitingOverride=true"))
            .ReadAsync<PagedResult<OvertimeRecordDto>>();
        awaiting.Items.Select(r => r.PublicId).Should().Equal(flagged.PublicId);

        (await team.Manager.PostAsync($"/api/overtime-records/{flagged.PublicId}/override-cap", new { reason = "Mine to release?" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "overriding a cap needs overtime.override (HR)");
        (await (await team.Hr.PostAsync($"/api/overtime-records/{flagged.PublicId}/override-cap", new { reason = "" })).ReadValidationErrorKeysAsync())
            .Should().Contain("reason");

        var released = await (await team.Hr.PostAsync($"/api/overtime-records/{flagged.PublicId}/override-cap", new { reason = "Export shipment deadline" }))
            .ReadAsync<OvertimeRecordDto>();
        released.OverrideReason.Should().Be("Export shipment deadline");
        released.CapOverriddenBy!.PublicId.Should().Be(team.HrRecord.PublicId);
        released.RawOtMinutes.Should().Be(150, "released in full, never truncated");
        released.IsPayrollReady.Should().BeTrue();

        var twice = await team.Hr.PostAsync($"/api/overtime-records/{flagged.PublicId}/override-cap", new { reason = "Again" });
        (await twice.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime.already_overridden");
        var nothingToOverride = await team.Hr.PostAsync($"/api/overtime-records/{withinCap.PublicId}/override-cap", new { reason = "Why" });
        (await nothingToOverride.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime.cap_not_exceeded");

        var ready = await (await team.Hr.GetAsync($"/api/overtime-records?employeeId={team.EmployeeRecord.PublicId}&payrollReady=true"))
            .ReadAsync<PagedResult<OvertimeRecordDto>>();
        ready.Items.Select(r => r.PublicId).Should().Equal(flagged.PublicId);
    }

    [Fact]
    public async Task HR_cant_release_their_own_OT_above_the_cap_BR09()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await team.Hr.CreateOvertimeRuleAsync(team.Org, dailyCap: 60);
        var own = await RecordAsync(team, team.HrRecord, Monday, 21, 0);

        var response = await team.Hr.PostAsync($"/api/overtime-records/{own.PublicId}/override-cap", new { reason = "Mine" });

        (await response.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("overtime.self_approval");
    }

    [Fact]
    public async Task OT_in_a_locked_month_cant_be_decided_FR10_1()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var august = new DateOnly(2026, 8, 3);
        var record = await RecordAsync(team, team.EmployeeRecord, august, 20, 0);
        await api.PeriodLocks.LockAsync(2026, 8);
        try
        {
            var response = await team.Manager.PostAsync($"/api/overtime-records/{record.PublicId}/approve");
            (await response.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime.period_locked");
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2026, 8);
        }
    }

    /// <summary>The employee works 09:00 to the given time on the date, and processing records the OT (company-default rule unless the test added one).</summary>
    private async Task<OvertimeRecord> RecordAsync(OvertimeTeam team, TestEmployee employee, DateOnly date, int outHour, int outMinute)
    {
        await api.WorkUntilAsync(employee, (date, outHour, outMinute));
        await api.ProcessAsync(date, date, employee);
        return (await api.OvertimeRecordsAsync(employee)).Single(r => r.AttendanceDate == date);
    }
}
