using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Capture.Punches;
using Attendance.Application.Processing;
using Attendance.Application.Processing.Daily;
using Attendance.Domain.Capture;
using Attendance.Domain.Identity;
using Attendance.Domain.Processing;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;

namespace Attendance.Api.Tests.Processing;

/// <summary>
/// The reads behind the attendance screens: the daily register and its summary (screen 19), one day in full
/// (the day drawer of screen 7), the punch screen's status (screen 6), and the preview and progress of a manual
/// processing run (screen 21). All of them are data-scoped (FR-8.3). The dates are 12–16 October 2026, a work
/// week with no holidays and none used by the other processing tests.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AttendanceReadApiTests(AttendanceApiFactory api)
{
    private static readonly DateOnly Monday = new(2026, 10, 12);
    private static readonly DateOnly Friday = new(2026, 10, 16);

    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Six = new(18, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_register_lists_processed_days_in_scope_with_filters_and_a_summary()
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org);
        var report = await api.CreateEmployeeAsync(org, manager);
        var stranger = await api.CreateEmployeeAsync(await api.CreateOrgAsync());
        await api.AssignShiftAsync(Nine, Six, manager, report, stranger);
        await api.AddPunchesAsync(report,
            (At(Monday, 9, 25), PunchType.In), (At(Monday, 18, 0), PunchType.Out), // late
            (At(Monday.AddDays(1), 9, 0), PunchType.In));                          // no out: anomaly
        await api.ProcessAsync(Monday, Friday, manager, report, stranger);

        var session = await api.SignInAsync(SystemRoles.Manager, manager);
        var range = $"fromDate={Monday:yyyy-MM-dd}&toDate={Friday:yyyy-MM-dd}";

        var all = await (await session.GetAsync($"/api/attendance/daily?{range}&pageSize=100")).ReadAsync<PagedResult<AttendanceDailyDto>>();
        all.TotalCount.Should().Be(10, "self and the reporting tree, five dates each; never the stranger");
        all.Items.Select(d => d.AttendanceDate).Should().BeInDescendingOrder();
        all.Items.Should().NotContain(d => d.Employee.PublicId == stranger.PublicId);

        var late = await (await session.GetAsync($"/api/attendance/daily?{range}&late=true")).ReadAsync<PagedResult<AttendanceDailyDto>>();
        late.Items.Should().ContainSingle().Which.LateInMinutes.Should().Be(25);

        var anomalies = await (await session.GetAsync($"/api/attendance/daily?{range}&anomaly=true")).ReadAsync<PagedResult<AttendanceDailyDto>>();
        anomalies.Items.Should().ContainSingle().Which.AttendanceDate.Should().Be(Monday.AddDays(1));

        var absent = await (await session.GetAsync($"/api/attendance/daily?{range}&status=Absent&employeeId={report.PublicId}"))
            .ReadAsync<PagedResult<AttendanceDailyDto>>();
        absent.TotalCount.Should().Be(3);

        var summary = await (await session.GetAsync($"/api/attendance/daily/summary?{range}&employeeId={report.PublicId}"))
            .ReadAsync<AttendanceDailySummaryDto>();
        summary.Should().BeEquivalentTo(new { Days = 5, Present = 2, Absent = 3, Late = 1, Anomalies = 1 });

        var outside = await (await session.GetAsync($"/api/attendance/daily?{range}&employeeId={stranger.PublicId}"))
            .ReadAsync<PagedResult<AttendanceDailyDto>>();
        outside.TotalCount.Should().Be(0, "an employee outside the scope never matches (FR-8.3)");

        var self = await api.SignInAsync(SystemRoles.Employee, report);
        var own = await (await self.GetAsync($"/api/attendance/daily?{range}")).ReadAsync<PagedResult<AttendanceDailyDto>>();
        own.Items.Should().OnlyContain(d => d.Employee.PublicId == report.PublicId).And.HaveCount(5);
    }

    [Fact]
    public async Task The_day_shows_the_punches_in_its_window_the_shift_and_the_processed_values()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(Nine, Six, employee);
        await api.AddPunchesAsync(employee,
            (At(Monday, 8, 50), PunchType.In),
            (At(Monday, 18, 10), PunchType.Out),
            (At(Monday.AddDays(1), 9, 0), PunchType.In)); // the next day's, not Monday's
        await api.ProcessAsync(Monday, Monday, employee);

        var session = await api.SignInAsync(SystemRoles.Employee, employee);
        var day = await (await session.GetAsync($"/api/attendance/day?employeeId={employee.PublicId}&date={Monday:yyyy-MM-dd}"))
            .ReadAsync<AttendanceDayDto>();

        day.Shift.Should().NotBeNull();
        day.Shift!.StartTime.Should().Be(Nine);
        day.WindowStartLocal.Should().Be(At(Monday, 7, 0), "two hours before the start");
        day.Punches.Select(p => p.PunchTimeLocal).Should().Equal(At(Monday, 8, 50), At(Monday, 18, 10));
        day.Processed.Should().NotBeNull();
        day.Processed!.Status.Should().Be(AttendanceStatus.Present);
        day.Processed.WorkedMinutes.Should().Be(500);
        day.IsEmployed.Should().BeTrue();

        var unprocessed = await (await session.GetAsync($"/api/attendance/day?employeeId={employee.PublicId}&date={Friday:yyyy-MM-dd}"))
            .ReadAsync<AttendanceDayDto>();
        unprocessed.Processed.Should().BeNull();
    }

    [Fact]
    public async Task Another_employees_day_is_not_found_IDOR()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        var colleague = await api.CreateEmployeeAsync(org);

        var session = await api.SignInAsync(SystemRoles.Employee, employee);
        var response = await session.GetAsync($"/api/attendance/day?employeeId={colleague.PublicId}&date={Monday:yyyy-MM-dd}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_punch_status_follows_the_callers_own_punches()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        var session = await api.SignInAsync(SystemRoles.Employee, employee);

        var before = await (await session.GetAsync("/api/punches/me")).ReadAsync<MyPunchStatusDto>();
        before.OpenPunch.Should().BeNull();
        before.Employee.PublicId.Should().Be(employee.PublicId);
        before.WorkLocation.Geofence.Should().BeNull();

        var punchIn = await session.PunchAsync("In");
        var punchedIn = await (await session.GetAsync("/api/punches/me")).ReadAsync<MyPunchStatusDto>();
        punchedIn.OpenPunch!.PublicId.Should().Be(punchIn.PublicId);

        await session.PunchAsync("Out");
        var punchedOut = await (await session.GetAsync("/api/punches/me")).ReadAsync<MyPunchStatusDto>();
        punchedOut.OpenPunch.Should().BeNull();
        punchedOut.LastPunch!.PunchType.Should().Be(PunchType.Out);

        var admin = await api.SignInAsync(await api.CreateRoleAsync(Permissions.Attendance.Punch));
        (await admin.GetAsync("/api/punches/me")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "no employee record to punch for");
    }

    [Fact]
    public async Task The_preview_counts_the_employee_days_a_run_will_calculate()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        var other = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(Nine, Six, employee, other);
        await api.ProcessAsync(Monday, Monday.AddDays(1), employee);

        var hr = await api.SignInAsync(SystemRoles.HROfficer);
        var preview = await (await hr.PostAsync("/api/attendance/processing/preview", new
        {
            fromDate = Monday,
            toDate = Friday,
            departmentId = org.Department.PublicId,
        })).ReadAsync<AttendanceProcessingPreviewDto>();

        preview.Should().BeEquivalentTo(new
        {
            DateCount = 5,
            EmployeeCount = 2,
            EmployeeDays = 10,
            OutsideEmploymentDays = 0,
            AlreadyProcessed = 2,
            IncludesToday = false,
        });
        preview.LockedDates.Should().BeEmpty();
    }

    [Fact]
    public async Task A_manual_run_records_its_progress_and_result_and_only_its_requester_and_HR_see_it()
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org);
        var report = await api.CreateEmployeeAsync(org, manager);
        await api.AssignShiftAsync(Nine, Six, manager, report);
        await api.AddPunchesAsync(report, (At(Monday, 9, 0), PunchType.In));

        var role = await api.CreateRoleAsync(Permissions.Attendance.Process);
        var session = await api.SignInAsync(role, manager);
        var queued = await (await session.PostAsync("/api/attendance/processing", new
        {
            fromDate = Monday,
            toDate = Friday,
            employeeIds = new[] { report.PublicId },
        })).ReadAsync<AttendanceProcessingQueuedDto>(HttpStatusCode.Accepted);
        await api.DrainBackgroundWorkAsync();

        var run = await (await session.GetAsync($"/api/attendance/processing/runs/{queued.RunId}")).ReadAsync<ProcessingRunDto>();
        run.Should().BeEquivalentTo(new
        {
            Status = ProcessingRunStatus.Succeeded,
            Scope = ProcessingRunScope.Employees,
            TotalEmployees = 1,
            TotalDays = 5,
            DaysDone = 5,
            Created = 5,
            Anomalies = 1,
            Attempts = 1,
            IsMine = true,
        });
        run.Employee!.PublicId.Should().Be(report.PublicId);
        run.FinishedAtUtc.Should().NotBeNull();

        var list = await (await session.GetAsync("/api/attendance/processing/runs")).ReadAsync<PagedResult<ProcessingRunDto>>();
        list.Items.Should().ContainSingle(r => r.PublicId == queued.RunId);

        var otherRequester = await api.SignInAsync(role, await api.CreateEmployeeAsync(org));
        (await otherRequester.GetAsync($"/api/attendance/processing/runs/{queued.RunId}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound, "someone else's run, without company scope");

        var hr = await api.SignInAsync(SystemRoles.HROfficer);
        var seenByHr = await (await hr.GetAsync($"/api/attendance/processing/runs/{queued.RunId}")).ReadAsync<ProcessingRunDto>();
        seenByHr.IsMine.Should().BeFalse();
    }

    private static DateTime At(DateOnly date, int hour, int minute) => date.ToDateTime(new TimeOnly(hour, minute));
}
