using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Leave;
using Attendance.Application.Organization;
using Attendance.Domain.Leave;
using Attendance.Domain.Scheduling;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Leave;

/// <summary>
/// Applying for leave (FR-6.3) and the submit checks of FR-6.4 and BR-08, the preview, the attachment and data
/// scoping (FR-8.3). Future dates are in March 2036, which no other test uses: Thursday 6 to Wednesday 12, under
/// "every Friday and the 2nd and 4th Saturday" Friday 7 and Saturday 8 are off.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LeaveApplicationApiTests(AttendanceApiFactory api)
{
    private const int Year = 2036;
    private static readonly DateOnly Thu6 = new(Year, 3, 6);
    private static readonly DateOnly Fri7 = new(Year, 3, 7);
    private static readonly DateOnly Sat8 = new(Year, 3, 8);
    private static readonly DateOnly Sun9 = new(Year, 3, 9);
    private static readonly DateOnly Mon10 = new(Year, 3, 10);
    private static readonly DateOnly Tue11 = new(Year, 3, 11);
    private static readonly DateOnly Wed12 = new(Year, 3, 12);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_preview_counts_working_days_explains_the_excluded_ones_and_shows_the_balance_after()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        await GiveWeeklyOffsAndAHolidayAsync(team);

        var preview = await (await team.Employee.PostAsync("/api/leave-applications/preview", new
        {
            leaveTypeId = team.LeaveType.PublicId,
            fromDate = Thu6,
            toDate = Wed12,
            isHalfDayStart = false,
            isHalfDayEnd = true,
        })).ReadAsync<LeavePreviewDto>();

        preview.WorkingDays.Should().Be(4);
        preview.TotalDays.Should().Be(3.5m);
        preview.Days.Should().Equal(
            new LeaveApplicationDayDto(Thu6, LeaveDayPortion.Full),
            new LeaveApplicationDayDto(Sun9, LeaveDayPortion.Full),
            new LeaveApplicationDayDto(Mon10, LeaveDayPortion.Full),
            new LeaveApplicationDayDto(Wed12, LeaveDayPortion.FirstHalf));
        preview.Excluded.Select(e => (e.Date, e.Reason)).Should().Equal(
            (Fri7, DayType.WeeklyOff), (Sat8, DayType.WeeklyOff), (Tue11, DayType.Holiday));
        preview.Excluded[2].HolidayName.Should().StartWith("Founders' Day");
        preview.Balances.Should().ContainSingle().Which.Should().Be(new LeaveBalanceImpactDto(Year, 10, 3.5m, 6.5m));
        preview.CanSubmit.Should().BeTrue();
        preview.Problems.Should().BeEmpty();

        // The submit counts exactly what the preview showed, and the days are reserved at once (BR-13).
        var response = await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Wed12, halfDayEnd: true, reason: " Visiting family ");
        var submitted = await response.ReadAsync<LeaveApplicationDto>(HttpStatusCode.Created);
        response.Headers.Location!.AbsolutePath.Should().Be($"/api/leave-applications/{submitted.PublicId}");
        submitted.Status.Should().Be(LeaveApplicationStatus.Pending);
        submitted.AwaitingLevel.Should().Be(LeaveApprovalLevel.Manager);
        submitted.TotalDays.Should().Be(3.5m);
        submitted.Days.Should().Equal(preview.Days);
        submitted.Reason.Should().Be("Visiting family");
        submitted.Employee.Should().Be(new EmployeeRef(team.EmployeeRecord.PublicId, team.EmployeeRecord.EmployeeCode, "Rafiq Islam"));
        submitted.HasAttachment.Should().BeFalse();

        var balance = await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year);
        balance.PendingDays.Should().Be(3.5m);
        balance.TakenDays.Should().Be(0);
        balance.AvailableDays.Should().Be(6.5m);

        // LeaveApplicationDays: one row per working day, none for the weekly offs and the holiday.
        var rows = await api.QueryDbAsync(db => db.LeaveApplicationDays.AsNoTracking()
            .Where(d => d.EmployeeId == team.EmployeeRecord.Id)
            .OrderBy(d => d.LeaveDate)
            .Select(d => d.LeaveDate)
            .ToListAsync(Ct));
        rows.Should().Equal(Thu6, Sun9, Mon10, Wed12);
    }

    [Fact]
    public async Task The_preview_lists_every_problem_the_submit_would_meet()
    {
        var team = await LeaveTeam.CreateAsync(api, Year, balanceDays: 1);
        await GiveWeeklyOffsAndAHolidayAsync(team);

        var preview = await (await team.Employee.PostAsync("/api/leave-applications/preview", new
        {
            leaveTypeId = team.LeaveType.PublicId,
            fromDate = Fri7,
            toDate = Mon10,
            isHalfDayStart = true,
            isHalfDayEnd = false,
        })).ReadAsync<LeavePreviewDto>();

        preview.CanSubmit.Should().BeFalse();
        preview.Problems.Select(p => p.Code).Should().Equal("leave.half_day_on_day_off", "leave.insufficient_balance");
        preview.Balances.Single().AvailableAfter.Should().Be(-1);

        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Fri7, Mon10, halfDayStart: true))
            .ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("leave.half_day_on_day_off");
    }

    [Fact]
    public async Task Sufficient_balance_is_required_for_paid_leave()
    {
        var team = await LeaveTeam.CreateAsync(api, Year, balanceDays: 2);

        var response = await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Mon10);

        var problem = await response.ReadProblemAsync(HttpStatusCode.BadRequest);
        problem.Extensions["code"]!.ToString().Should().Be("leave.insufficient_balance");
        problem.Detail.Should().Contain("only 2 are available");
        (await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year)).PendingDays.Should().Be(0);
    }

    [Fact]
    public async Task Without_a_balance_for_the_year_paid_leave_is_refused_but_unpaid_leave_is_recorded()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var nextYear = new DateOnly(Year + 1, 3, 3);

        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, nextYear, nextYear)).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
            .Should().Be("leave.no_balance");

        var unpaid = await team.Hr.CreateLeaveTypeAsync(annualEntitlementDays: 0, isPaid: false);
        await team.Employee.ApplyAsync(unpaid, nextYear, nextYear.AddDays(1));

        var balance = await team.Hr.BalanceAsync(team.EmployeeRecord, unpaid, Year + 1);
        balance.PendingDays.Should().Be(2);
        balance.AvailableDays.Should().Be(-2, "unpaid leave is on record even without entitlement");
    }

    [Fact]
    public async Task An_application_that_overlaps_an_existing_one_is_refused_until_that_one_is_cancelled()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var first = await team.Employee.ApplyAsync(team.LeaveType, Thu6, Mon10);
        var sick = await team.Hr.CreateLeaveTypeAsync();
        await team.Hr.SetBalanceAsync(team.EmployeeRecord, sick, Year, 5);

        // Another leave type doesn't make it any less of an overlap.
        var problem = await (await team.Employee.SubmitLeaveAsync(sick, Mon10, Wed12)).ReadProblemAsync(HttpStatusCode.Conflict);
        problem.Extensions["code"]!.ToString().Should().Be("leave.overlap");
        problem.Detail.Should().Be("Leave overlaps an existing application from 6–10 Mar 2036. Cancel that one first, or pick different dates.");

        (await team.Employee.PostAsync($"/api/leave-applications/{first.PublicId}/cancel")).StatusCode.Should().Be(HttpStatusCode.OK);
        await team.Employee.ApplyAsync(sick, Mon10, Wed12);
    }

    [Fact]
    public async Task A_range_entirely_on_weekly_offs_and_holidays_is_refused()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        await GiveWeeklyOffsAndAHolidayAsync(team);

        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Fri7, Sat8)).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
            .Should().Be("leave.no_working_days");
        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Tue11, Tue11)).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
            .Should().Be("leave.no_working_days");
    }

    [Fact]
    public async Task The_notice_period_is_respected()
    {
        var team = await LeaveTeam.CreateAsync(api, LeaveApi.Today.Year, noticeDays: 7);
        var tooSoon = LeaveApi.Today.AddDays(2);

        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, tooSoon, tooSoon)).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
            .Should().Be("leave.notice_required");
    }

    [Fact]
    public async Task Leave_cant_be_applied_for_a_locked_period_BR_08()
    {
        var team = await LeaveTeam.CreateAsync(api, 2038);
        await api.PeriodLocks.LockAsync(2038, 5);
        try
        {
            var problem = await (await team.Employee.SubmitLeaveAsync(team.LeaveType, new DateOnly(2038, 4, 29), new DateOnly(2038, 5, 3)))
                .ReadProblemAsync(HttpStatusCode.Conflict);

            problem.Extensions["code"]!.ToString().Should().Be("leave.period_locked");
            problem.Detail.Should().StartWith("May 2038 is locked");
            await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(2038, 4, 27), new DateOnly(2038, 4, 28));
        }
        finally
        {
            await api.PeriodLocks.UnlockAsync(2038, 5);
        }
    }

    [Fact]
    public async Task A_required_attachment_is_checked_stored_outside_the_web_root_and_served_only_in_scope()
    {
        var team = await LeaveTeam.CreateAsync(api, Year, requiresAttachment: true);
        // Other tests store files under the same root (report exports), so count rather than expect an empty folder.
        var filesBefore = StoredFiles();

        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Thu6)).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
            .Should().Be("leave.attachment_required");
        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Thu6, attachment: ("not a pdf"u8.ToArray(), "note.pdf", "application/pdf")))
            .ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("leave.invalid_attachment");
        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Thu6, attachment: (LeaveApi.PdfBytes, "run.exe", "application/pdf")))
            .ReadValidationErrorKeysAsync()).Should().Contain("attachment");
        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Thu6, attachment: (LeaveApi.PdfBytes, "note.pdf", "image/png")))
            .ReadValidationErrorKeysAsync()).Should().Contain("attachment");
        StoredFiles().Should().BeEquivalentTo(filesBefore, "refused uploads are never stored");

        var submitted = await (await team.Employee.SubmitLeaveAsync(
                team.LeaveType, Thu6, Thu6, attachment: (LeaveApi.PdfBytes, "medical certificate.pdf", "application/pdf")))
            .ReadAsync<LeaveApplicationDto>(HttpStatusCode.Created);
        submitted.HasAttachment.Should().BeTrue();

        var stored = await api.QueryDbAsync(db => db.LeaveApplications.Where(a => a.PublicId == submitted.PublicId).Select(a => a.AttachmentPath).SingleAsync(Ct));
        stored.Should().MatchRegex(@"^leave/\d{4}/\d{2}/[0-9a-f]{32}\.pdf$", "a generated name, never the uploaded one");

        var download = await team.Manager.GetAsync($"/api/leave-applications/{submitted.PublicId}/attachment");
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        download.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        (await download.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(LeaveApi.PdfBytes);

        var outsider = await OutsiderAsync();
        (await outsider.GetAsync($"/api/leave-applications/{submitted.PublicId}/attachment")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private string[] StoredFiles() => Directory.Exists(api.UploadDirectory)
        ? Directory.GetFiles(api.UploadDirectory, "*", SearchOption.AllDirectories)
        : [];

    [Fact]
    public async Task Applications_are_data_scoped_and_unreachable_outside_the_scope_FR_8_3()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, Thu6, Thu6);
        var outsider = await OutsiderAsync();
        var path = $"/api/leave-applications/{application.PublicId}";

        (await outsider.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.PostAsync($"{path}/approve")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.PostAsync($"{path}/reject", new { comment = "No" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.PostAsync($"{path}/cancel")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await outsider.GetAsync($"/api/leave-applications?employeeId={team.EmployeeRecord.PublicId}"))
            .ReadAsync<PagedResult<LeaveApplicationDto>>()).Items.Should().BeEmpty();

        // The manager's inbox: their report's pending application.
        var inbox = await (await team.Manager.GetAsync("/api/leave-applications?status=Pending"))
            .ReadAsync<PagedResult<LeaveApplicationDto>>();
        inbox.Items.Should().ContainSingle().Which.PublicId.Should().Be(application.PublicId);

        // An employee sees only their own, and can't decide anything.
        var colleague = await api.CreateEmployeeAsync(team.Org, team.ManagerRecord);
        using var colleagueSession = await api.SignInAsync(SystemRoles.Employee, colleague);
        (await colleagueSession.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await colleagueSession.PostAsync($"{path}/approve")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_account_without_an_employee_record_cant_apply()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);

        (await (await team.Hr.SubmitLeaveAsync(team.LeaveType, Thu6, Thu6)).ReadProblemCodeAsync(HttpStatusCode.Forbidden))
            .Should().Be("leave.no_employee_record");
    }

    [Fact]
    public async Task Submitting_needs_valid_fields()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);

        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Mon10, Thu6)).ReadValidationErrorKeysAsync()).Should().Contain("toDate");
        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Thu6, reason: " ")).ReadValidationErrorKeysAsync()).Should().Contain("reason");
        (await (await team.Employee.SubmitLeaveAsync(team.LeaveType, Thu6, Thu6, halfDayStart: true, halfDayEnd: true))
            .ReadValidationErrorKeysAsync()).Should().Contain("isHalfDayEnd");
    }

    /// <summary>Weekly offs every Friday and the 2nd and 4th Saturday, and a holiday on Tuesday 11 March at the team's location only.</summary>
    private static async Task GiveWeeklyOffsAndAHolidayAsync(LeaveTeam team)
    {
        var pattern = await team.Hr.CreateFridayAndAlternateSaturdaysAsync();
        await team.Hr.SetScheduleAsync(team.EmployeeRecord, defaultShiftId: null, pattern.PublicId);
        (await team.Hr.PostAsync("/api/holidays", new
        {
            name = $"Founders' Day {Guid.NewGuid():N}",
            holidayDate = Tue11,
            workLocationIds = new[] { team.Org.WorkLocation.PublicId },
        })).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<ApiSession> OutsiderAsync()
    {
        var org = await api.CreateOrgAsync();
        return await api.SignInAsync(SystemRoles.Manager, await api.CreateEmployeeAsync(org));
    }
}
