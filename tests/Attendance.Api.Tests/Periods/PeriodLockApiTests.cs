using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Capture;
using Attendance.Application.Leave;
using Attendance.Application.Periods;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Leave;
using Attendance.Domain.Periods;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Periods;

/// <summary>
/// The period lock (FR-10): once a month is locked, nothing may change its attendance, and the refusal comes from
/// the handlers themselves (a guard clause), whatever client sent the request. Each test locks a 2025 month of its
/// own; locks are company-wide, so no other test may use these months.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PeriodLockApiTests(AttendanceApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_punch_for_a_locked_month_is_refused_with_the_reason()
    {
        var org = await api.CreateOrgAsync();
        var rafiq = await api.CreateEmployeeAsync(org);
        using var admin = await api.SignInAsync(SystemRoles.Admin);

        await api.PeriodLocks.LockAsync(2025, 2);
        try
        {
            var result = await (await admin.ImportPunchesAsync("gate-1.csv", $"""
                EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef
                {rafiq.EmployeeCode},2025-02-10 08:55:00,In,GATE-1,LOCK-1
                {rafiq.EmployeeCode},2025-03-03 08:58:00,In,GATE-1,LOCK-2
                """)).ReadAsync<PunchImportResult>();

            result.Imported.Should().Be(1, "the March punch is in an open month");
            result.Failed.Should().Be(1);
            var error = result.Errors.Should().ContainSingle().Subject;
            error.RowNumber.Should().Be(2);
            error.Column.Should().Be("PunchTime");
            error.Message.Should().Be(
                "February 2025 is locked for attendance, so an imported punch can't change it. HR must unlock the month first.");

            var stored = await api.QueryDbAsync(db => db.PunchLogs.Where(p => p.EmployeeId == rafiq.Id).Select(p => p.PunchTimeUtc).ToListAsync(Ct));
            stored.Should().ContainSingle().Which.Should().Be(BusinessTime.ToUtc(new DateTime(2025, 3, 3, 8, 58, 0)));
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2025, 2);
        }
    }

    [Fact]
    public async Task A_leave_approval_in_a_locked_month_is_refused_with_the_reason()
    {
        var team = await LeaveTeam.CreateAsync(api, 2025);
        var application = await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(2025, 3, 10), new DateOnly(2025, 3, 11));

        await api.PeriodLocks.LockAsync(2025, 3);
        try
        {
            var problem = await (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve"))
                .ReadProblemAsync(HttpStatusCode.Conflict);

            problem.Extensions["code"]!.ToString().Should().Be("leave.period_locked");
            problem.Detail.Should().StartWith("March 2025 is locked");

            var after = await (await team.Manager.GetAsync($"/api/leave-applications/{application.PublicId}")).ReadAsync<LeaveApplicationDto>();
            after.Status.Should().Be(LeaveApplicationStatus.Pending);
            (await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, 2025)).TakenDays.Should().Be(0);
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2025, 3);
        }

        (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve")).StatusCode
            .Should().Be(HttpStatusCode.OK, "once HR unlocks the month the decision goes through");
    }

    [Fact]
    public async Task A_processing_run_over_a_locked_month_is_refused_with_the_reason()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);

        await api.PeriodLocks.LockAsync(2025, 4);
        try
        {
            var problem = await (await hr.PostAsync("/api/attendance/processing", new
            {
                fromDate = new DateOnly(2025, 3, 28),
                toDate = new DateOnly(2025, 4, 3),
                employeeIds = new[] { employee.PublicId },
            })).ReadProblemAsync(HttpStatusCode.Conflict);

            problem.Extensions["code"]!.ToString().Should().Be(PeriodErrors.LockedCode);
            problem.Detail.Should().Be("April 2025 is locked for attendance, so processing can't change it. HR must unlock the month first.");
            (await api.DailyRowsAsync(employee)).Should().BeEmpty("nothing was queued");
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2025, 4);
        }
    }

    [Fact]
    public async Task Processing_jobs_skip_the_dates_of_a_locked_month_and_leave_its_rows_alone()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.ProcessAsync(new DateOnly(2025, 5, 30), new DateOnly(2025, 5, 31), employee);
        var mayBefore = await api.DailyRowsAsync(employee);
        await api.AddPunchesAsync(employee, (new DateTime(2025, 5, 31, 9, 0, 0), PunchType.In));

        await api.PeriodLocks.LockAsync(2025, 5);
        try
        {
            // What the nightly run or a recalculation does: a range across the locked month's end.
            var summary = await api.ProcessAsync(new DateOnly(2025, 5, 30), new DateOnly(2025, 6, 2), employee);

            summary.Created.Should().Be(2, "only 1 and 2 June are open");
            var rows = await api.DailyRowsAsync(employee);
            rows.Select(r => r.AttendanceDate).Should().Equal(
                new DateOnly(2025, 5, 30), new DateOnly(2025, 5, 31), new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 2));
            rows.Take(2).Should().BeEquivalentTo(mayBefore, "the punch added to 31 May mustn't reach a locked month");
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2025, 5);
        }
    }

    [Fact]
    public async Task Regularizations_for_a_locked_month_can_be_neither_raised_nor_decided()
    {
        var org = await api.CreateOrgAsync();
        var managerRecord = await api.CreateEmployeeAsync(org);
        var employeeRecord = await api.CreateEmployeeAsync(org, managerRecord);
        using var manager = await api.SignInAsync(SystemRoles.Manager, managerRecord);
        using var employee = await api.SignInAsync(SystemRoles.Employee, employeeRecord);
        var pending = await employee.RaiseRegularizationAsync(new DateOnly(2025, 7, 7));

        await api.PeriodLocks.LockAsync(2025, 7);
        try
        {
            var raise = await employee.PostAsync("/api/regularizations", new
            {
                attendanceDate = new DateOnly(2025, 7, 8),
                requestedInLocal = "2025-07-08T09:00:00",
                reason = "Forgot to punch",
            });
            (await raise.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be(PeriodErrors.LockedCode);

            var approve = await manager.PostAsync($"/api/regularizations/{pending.PublicId}/approve");
            var problem = await approve.ReadProblemAsync(HttpStatusCode.Conflict);
            problem.Extensions["code"]!.ToString().Should().Be(PeriodErrors.LockedCode);
            problem.Detail.Should().StartWith("July 2025 is locked for attendance, so a regularization can't change it.");
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2025, 7);
        }
    }

    [Fact]
    public async Task HR_locks_an_ended_month_and_only_an_HR_manager_unlocks_it_with_a_reason_that_is_audited()
    {
        using var officer = await api.SignInAsync(SystemRoles.HROfficer);
        using var manager = await api.SignInAsync(SystemRoles.HRManager);

        var locked = await (await officer.PostAsync("/api/attendance-periods/2025/9/lock")).ReadAsync<AttendancePeriodDto>();
        locked.Status.Should().Be(AttendancePeriodStatus.Locked);
        locked.LockedAtUtc.Should().NotBeNull();

        (await (await officer.PostAsync("/api/attendance-periods/2025/9/lock")).ReadProblemCodeAsync(HttpStatusCode.Conflict))
            .Should().Be("period.already_locked");

        // Unlocking is period.unlock, which only the HRManager bundle has (FR-10.2).
        (await officer.PostAsync("/api/attendance-periods/2025/9/unlock", new { reason = "Missing night-shift punches" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await manager.PostAsync("/api/attendance-periods/2025/9/unlock", new { reason = "   " })).ReadValidationErrorKeysAsync())
            .Should().Contain("reason");

        var unlocked = await (await manager.PostAsync("/api/attendance-periods/2025/9/unlock", new { reason = "Missing night-shift punches" }))
            .ReadAsync<AttendancePeriodDto>();
        unlocked.Status.Should().Be(AttendancePeriodStatus.Open);
        unlocked.UnlockReason.Should().Be("Missing night-shift punches");

        var audit = await api.QueryDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityName == "AttendancePeriod" && a.EntityId == "2025-09")
            .OrderBy(a => a.Id)
            .ToListAsync(Ct));
        audit.Select(a => a.Action).Should().Equal("Lock", "Unlock");
        audit[0].UserId.Should().Be(officer.User.PublicId.ToString());
        var unlock = audit[1];
        unlock.UserId.Should().Be(manager.User.PublicId.ToString());
        unlock.UserName.Should().Be(manager.User.Email);
        unlock.OldValues.Should().Contain("\"status\":\"Locked\"");
        unlock.NewValues.Should().Contain("\"status\":\"Open\"").And.Contain("\"reason\":\"Missing night-shift punches\"");
        unlock.CorrelationId.Should().NotBeNullOrWhiteSpace();

        (await (await manager.PostAsync("/api/attendance-periods/2025/9/unlock", new { reason = "Again" })).ReadProblemCodeAsync(HttpStatusCode.Conflict))
            .Should().Be("period.not_locked");
    }

    [Fact]
    public async Task A_month_that_has_not_ended_cannot_be_locked()
    {
        using var officer = await api.SignInAsync(SystemRoles.HROfficer);
        var today = BusinessTime.Today(DateTime.UtcNow);

        (await (await officer.PostAsync($"/api/attendance-periods/{today.Year}/{today.Month}/lock")).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
            .Should().Be("period.not_ended");

        var year = await (await officer.GetAsync($"/api/attendance-periods?year={today.Year}")).ReadAsync<List<AttendancePeriodDto>>();
        year.Should().HaveCount(12);
        year.Single(p => p.Month == today.Month).CanLock.Should().BeFalse();
    }

    [Fact]
    public async Task The_audit_log_cannot_be_changed_or_deleted()
    {
        using var officer = await api.SignInAsync(SystemRoles.HROfficer);
        (await officer.PostAsync("/api/attendance-periods/2025/1/lock")).StatusCode.Should().Be(HttpStatusCode.OK);
        try
        {
            var update = () => api.QueryDbAsync(db => db.Database.ExecuteSqlAsync(
                $"UPDATE AuditLogs SET Action = N'Tampered' WHERE EntityName = N'AttendancePeriod' AND EntityId = N'2025-01'", Ct));
            var delete = () => api.QueryDbAsync(db => db.Database.ExecuteSqlAsync(
                $"DELETE FROM AuditLogs WHERE EntityName = N'AttendancePeriod' AND EntityId = N'2025-01'", Ct));

            (await update.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()).Which.Number.Should().Be(51020);
            (await delete.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()).Which.Number.Should().Be(51020);
            (await api.QueryDbAsync(db => db.AuditLogs.CountAsync(a => a.EntityId == "2025-01" && a.Action == "Lock", Ct))).Should().Be(1);
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2025, 1);
        }
    }
}
