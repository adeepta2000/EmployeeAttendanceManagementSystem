using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Capture;
using Attendance.Application.Organization;
using Attendance.Domain.Capture;
using Attendance.Domain.Processing;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Capture;

/// <summary>
/// Regularization requests (FR-3.5): the employee raises, changes and cancels; a manager approves or
/// rejects with a comment; nobody decides their own (BR-09); approval overlays the raw punches and never
/// changes them (BR-10); and data scoping with IDOR defence on every <c>{publicId}</c> route (FR-8.3).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RegularizationApiTests(AttendanceApiFactory api)
{
    private static readonly DateOnly Date = new(2026, 11, 2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_employee_raises_a_request_and_their_manager_approves_it_with_a_comment()
    {
        var team = await TeamAsync();

        var response = await team.Employee.PostAsync("/api/regularizations", new
        {
            attendanceDate = Date,
            requestedInLocal = "2026-11-02T08:55:00",
            requestedOutLocal = "2026-11-02T18:05:00",
            reason = " Card reader was down at the gate ",
        });
        var raised = await response.ReadAsync<RegularizationDto>(HttpStatusCode.Created);
        response.Headers.Location!.AbsolutePath.Should().Be($"/api/regularizations/{raised.PublicId}");
        raised.Status.Should().Be(RegularizationStatus.Pending);
        raised.Employee.Should().Be(new EmployeeRef(team.EmployeeRecord.PublicId, team.EmployeeRecord.EmployeeCode, "Rafiq Islam"));
        raised.RequestedInLocal.Should().Be(new DateTime(2026, 11, 2, 8, 55, 0));
        raised.RequestedOutLocal.Should().Be(new DateTime(2026, 11, 2, 18, 5, 0));
        raised.Reason.Should().Be("Card reader was down at the gate");
        raised.Approver.Should().BeNull();

        var approved = await (await team.Manager.PostAsync($"/api/regularizations/{raised.PublicId}/approve", new { comment = "Confirmed with security" }))
            .ReadAsync<RegularizationDto>();

        approved.Status.Should().Be(RegularizationStatus.Approved);
        approved.Approver.Should().Be(new EmployeeRef(team.ManagerRecord.PublicId, team.ManagerRecord.EmployeeCode, "Nusrat Jahan"));
        approved.ApproverComment.Should().Be("Confirmed with security");
        approved.ApprovedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        approved.AppliedToAttendance.Should().BeFalse("processing applies it later");
        api.Recalculations.For(team.EmployeeRecord).Should().ContainSingle().Which
            .Should().Match<AttendanceRecalculationRequested>(r =>
                r.From == Date && r.To == Date && r.Reason == RecalculationReason.RegularizationApproved);
    }

    [Fact]
    public async Task Approval_layers_over_the_raw_punches_and_never_changes_them()
    {
        var team = await TeamAsync();
        await team.Employee.PunchAsync("In");
        var before = await RawPunchesAsync(team.EmployeeRecord);

        var request = await team.Employee.RaiseRegularizationAsync(Date, requestedIn: "09:00", requestedOut: "2026-11-02T18:00:00");
        (await team.Manager.PostAsync($"/api/regularizations/{request.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await RawPunchesAsync(team.EmployeeRecord);
        after.Should().BeEquivalentTo(before, o => o.WithStrictOrdering(), "BR-10: a regularization never edits a raw punch");
        after.Should().OnlyContain(p => p.UpdatedAt == null);
        (await api.QueryDbAsync(db => db.AttendanceRegularizations.CountAsync(r => r.EmployeeId == team.EmployeeRecord.Id, Ct))).Should().Be(1);
    }

    [Fact]
    public async Task A_rejection_needs_a_comment()
    {
        var team = await TeamAsync();
        var request = await team.Employee.RaiseRegularizationAsync(Date);

        (await (await team.Manager.PostAsync($"/api/regularizations/{request.PublicId}/reject", new { comment = " " }))
            .ReadValidationErrorKeysAsync()).Should().Contain("comment");

        var rejected = await (await team.Manager.PostAsync($"/api/regularizations/{request.PublicId}/reject", new { comment = "No gate record that morning" }))
            .ReadAsync<RegularizationDto>();
        rejected.Status.Should().Be(RegularizationStatus.Rejected);
        rejected.ApproverComment.Should().Be("No gate record that morning");
        api.Recalculations.For(team.EmployeeRecord).Should().BeEmpty();
    }

    [Fact]
    public async Task Nobody_approves_or_rejects_their_own_request_even_with_HR_powers_BR_09()
    {
        // HR Officer holds regularization.request, regularization.approve and company-wide scope.
        var org = await api.CreateOrgAsync();
        var officer = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HROfficer, officer);
        var own = await hr.RaiseRegularizationAsync(Date);

        var approve = await hr.PostAsync($"/api/regularizations/{own.PublicId}/approve", new { comment = "Fine by me" });
        var reject = await hr.PostAsync($"/api/regularizations/{own.PublicId}/reject", new { comment = "Not fine" });

        (await approve.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("regularization.self_approval");
        (await reject.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("regularization.self_approval");
        (await (await hr.GetAsync($"/api/regularizations/{own.PublicId}")).ReadAsync<RegularizationDto>())
            .Status.Should().Be(RegularizationStatus.Pending);

        // A manager who raises a request of their own can't approve it either.
        var team = await TeamAsync();
        var managers = await team.Manager.RaiseRegularizationAsync(Date);
        (await (await team.Manager.PostAsync($"/api/regularizations/{managers.PublicId}/approve")).ReadProblemCodeAsync(HttpStatusCode.Forbidden))
            .Should().Be("regularization.self_approval");
    }

    [Fact]
    public async Task A_decided_or_cancelled_request_cant_be_decided_again()
    {
        var team = await TeamAsync();
        var approved = await team.Employee.RaiseRegularizationAsync(Date);
        (await team.Manager.PostAsync($"/api/regularizations/{approved.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);

        var cancelled = await team.Employee.RaiseRegularizationAsync(Date.AddDays(1));
        (await (await team.Employee.PostAsync($"/api/regularizations/{cancelled.PublicId}/cancel")).ReadAsync<RegularizationDto>())
            .Status.Should().Be(RegularizationStatus.Cancelled);

        (await (await team.Manager.PostAsync($"/api/regularizations/{approved.PublicId}/reject", new { comment = "Changed my mind" }))
            .ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("regularization.not_pending");
        (await (await team.Manager.PostAsync($"/api/regularizations/{cancelled.PublicId}/approve"))
            .ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("regularization.not_pending");
        (await (await team.Employee.PostAsync($"/api/regularizations/{approved.PublicId}/cancel"))
            .ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("regularization.not_pending");
    }

    [Fact]
    public async Task The_requester_changes_or_cancels_a_pending_request_and_nobody_else_can()
    {
        var team = await TeamAsync();
        var request = await team.Employee.RaiseRegularizationAsync(Date, requestedIn: "09:00");

        var updated = await (await team.Employee.PutAsync($"/api/regularizations/{request.PublicId}", new
        {
            requestedInLocal = "2026-11-02T22:00:00",
            requestedOutLocal = "2026-11-03T06:00:00",
            reason = "It was the night shift",
        })).ReadAsync<RegularizationDto>();
        updated.RequestedInLocal.Should().Be(new DateTime(2026, 11, 2, 22, 0, 0));
        updated.RequestedOutLocal.Should().Be(new DateTime(2026, 11, 3, 6, 0, 0));
        updated.Reason.Should().Be("It was the night shift");

        // The manager can see it (it is in their scope) but it isn't theirs to change.
        (await (await team.Manager.PutAsync($"/api/regularizations/{request.PublicId}", new { requestedInLocal = "2026-11-02T09:00:00", reason = "x" }))
            .ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("regularization.not_requester");
        (await (await team.Manager.PostAsync($"/api/regularizations/{request.PublicId}/cancel"))
            .ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("regularization.not_requester");
    }

    [Fact]
    public async Task One_pending_request_per_date()
    {
        var team = await TeamAsync();
        await team.Employee.RaiseRegularizationAsync(Date);

        var second = await team.Employee.PostAsync("/api/regularizations", new
        {
            attendanceDate = Date, requestedOutLocal = "2026-11-02T18:00:00", reason = "And the out punch",
        });

        (await second.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("regularization.pending_exists");
    }

    [Theory]
    [InlineData(null, null, "requestedOutLocal")]
    [InlineData("2026-11-02T09:00:00Z", null, "requestedInLocal")]
    public async Task Requests_need_local_times(string? requestedIn, string? requestedOut, string field)
    {
        var team = await TeamAsync();

        var response = await team.Employee.PostAsync("/api/regularizations", new
        {
            attendanceDate = Date, requestedInLocal = requestedIn, requestedOutLocal = requestedOut, reason = "Missed punch",
        });

        (await response.ReadValidationErrorKeysAsync()).Should().Contain(field);
    }

    [Theory]
    [InlineData("2026-11-03T09:00:00", null)]
    [InlineData("2026-11-02T18:00:00", "2026-11-02T09:00:00")]
    public async Task Times_that_dont_fit_the_date_are_refused(string? requestedIn, string? requestedOut)
    {
        var team = await TeamAsync();

        var response = await team.Employee.PostAsync("/api/regularizations", new
        {
            attendanceDate = Date, requestedInLocal = requestedIn, requestedOutLocal = requestedOut, reason = "Missed punch",
        });

        (await response.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("regularization.invalid_times");
    }

    [Fact]
    public async Task A_request_cant_be_for_the_future_or_before_joining()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org, joiningDate: new DateOnly(2026, 6, 1));
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).AddDays(1);

        var future = await session.PostAsync("/api/regularizations", new
        {
            attendanceDate = tomorrow, requestedInLocal = $"{tomorrow:yyyy-MM-dd}T09:00:00", reason = "Ahead of time",
        });
        var beforeJoining = await session.PostAsync("/api/regularizations", new
        {
            attendanceDate = new DateOnly(2026, 5, 31), requestedInLocal = "2026-05-31T09:00:00", reason = "Too early",
        });

        (await future.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("regularization.invalid_times");
        (await beforeJoining.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("regularization.before_joining");
    }

    [Fact]
    public async Task Requests_are_scoped_and_one_outside_the_scope_is_a_404_on_every_route()
    {
        var team = await TeamAsync();
        var request = await team.Employee.RaiseRegularizationAsync(Date);

        // Another manager with their own team: the request is outside their scope.
        var other = await TeamAsync();
        foreach (var call in new Func<Task<HttpResponseMessage>>[]
        {
            () => other.Manager.GetAsync($"/api/regularizations/{request.PublicId}"),
            () => other.Manager.PostAsync($"/api/regularizations/{request.PublicId}/approve"),
            () => other.Manager.PostAsync($"/api/regularizations/{request.PublicId}/reject", new { comment = "No" }),
            () => other.Manager.PostAsync($"/api/regularizations/{request.PublicId}/cancel"),
            () => other.Manager.PutAsync($"/api/regularizations/{request.PublicId}", new { requestedInLocal = "2026-11-02T09:00:00", reason = "x" }),
            () => other.Employee.GetAsync($"/api/regularizations/{request.PublicId}"),
        })
        {
            (await call()).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        var inbox = await (await team.Manager.GetAsync("/api/regularizations?status=Pending")).ReadAsync<PagedResult<RegularizationDto>>();
        inbox.Items.Select(r => r.PublicId).Should().Contain(request.PublicId);
        var otherInbox = await (await other.Manager.GetAsync("/api/regularizations?status=Pending")).ReadAsync<PagedResult<RegularizationDto>>();
        otherInbox.Items.Select(r => r.PublicId).Should().NotContain(request.PublicId);

        // HR sees the whole company.
        using var hr = await api.SignInAsync(SystemRoles.HROfficer);
        (await hr.GetAsync($"/api/regularizations/{request.PublicId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Deciding_needs_the_approve_permission()
    {
        var team = await TeamAsync();
        var org = await api.CreateOrgAsync();
        var colleague = await api.CreateEmployeeAsync(org);
        using var employee = await api.SignInAsync(SystemRoles.Employee, colleague);
        var request = await team.Employee.RaiseRegularizationAsync(Date);

        (await employee.PostAsync($"/api/regularizations/{request.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task<Team> TeamAsync()
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org, firstName: "Nusrat", lastName: "Jahan");
        var employee = await api.CreateEmployeeAsync(org, manager, firstName: "Rafiq", lastName: "Islam");
        return new Team(
            manager,
            employee,
            await api.SignInAsync(SystemRoles.Manager, manager),
            await api.SignInAsync(SystemRoles.Employee, employee));
    }

    private Task<List<PunchLog>> RawPunchesAsync(TestEmployee employee) =>
        api.QueryDbAsync(db => db.PunchLogs.AsNoTracking().Where(p => p.EmployeeId == employee.Id).OrderBy(p => p.Id).ToListAsync(Ct));

    private sealed record Team(TestEmployee ManagerRecord, TestEmployee EmployeeRecord, ApiSession Manager, ApiSession Employee);
}
