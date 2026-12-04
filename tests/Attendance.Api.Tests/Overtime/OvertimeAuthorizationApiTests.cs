using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Overtime;
using Attendance.Domain.Common;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Shared.Paging;
using FluentAssertions;

namespace Attendance.Api.Tests.Overtime;

/// <summary>
/// OT authorizations (FR-5.5): a manager raises one for a report before the day, never for themselves (BR-09),
/// only inside their scope (FR-8.3), and can change or cancel it until the day has passed. Dates are relative to
/// today in Asia/Dhaka.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OvertimeAuthorizationApiTests(AttendanceApiFactory api)
{
    private static DateOnly Today => BusinessTime.Today(DateTime.UtcNow);

    [Fact]
    public async Task A_manager_authorizes_a_reports_OT_before_the_day_and_changes_or_cancels_it()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var tomorrow = Today.AddDays(1);

        var created = await (await team.Manager.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, tomorrow, 120)))
            .ReadAsync<OvertimeAuthorizationDto>(HttpStatusCode.Created);

        created.Status.Should().Be(OvertimeAuthorizationStatus.Authorized);
        created.AuthorizedMinutes.Should().Be(120);
        created.Employee.PublicId.Should().Be(team.EmployeeRecord.PublicId);
        created.RequestedBy.PublicId.Should().Be(team.ManagerRecord.PublicId);
        api.Recalculations.For(team.EmployeeRecord).Should().ContainSingle(e =>
            e.Reason == RecalculationReason.OvertimeAuthorizationChanged && e.From == tomorrow && e.To == tomorrow);

        var duplicate = await team.Manager.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, tomorrow, 60));
        (await duplicate.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime_authorization.exists");

        var updated = await (await team.Manager.PutAsync($"/api/overtime-authorizations/{created.PublicId}", new { authorizedMinutes = 90, reason = "Shorter run" }))
            .ReadAsync<OvertimeAuthorizationDto>();
        updated.AuthorizedMinutes.Should().Be(90);
        updated.Reason.Should().Be("Shorter run");

        var cancelled = await (await team.Manager.PostAsync($"/api/overtime-authorizations/{created.PublicId}/cancel"))
            .ReadAsync<OvertimeAuthorizationDto>();
        cancelled.Status.Should().Be(OvertimeAuthorizationStatus.Cancelled);
        cancelled.CancelledBy!.PublicId.Should().Be(team.ManagerRecord.PublicId);

        var again = await team.Manager.PostAsync($"/api/overtime-authorizations/{created.PublicId}/cancel");
        (await again.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime_authorization.not_changeable");

        // Once cancelled, the date is free for a new authorization.
        (await team.Manager.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, tomorrow, 60)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // The employee sees what was authorized for them.
        var own = await (await team.Employee.GetAsync("/api/overtime-authorizations"))
            .ReadAsync<PagedResult<OvertimeAuthorizationDto>>();
        own.Items.Should().HaveCount(2).And.OnlyContain(a => a.Employee.PublicId == team.EmployeeRecord.PublicId);
    }

    [Fact]
    public async Task OT_is_authorized_today_or_later_never_after_the_day()
    {
        var team = await OvertimeTeam.CreateAsync(api);

        (await team.Manager.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, Today, 60)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var yesterday = await team.Manager.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, Today.AddDays(-1), 60));
        (await yesterday.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("overtime_authorization.past_date");
    }

    [Fact]
    public async Task Nobody_authorizes_their_own_OT_BR09()
    {
        var team = await OvertimeTeam.CreateAsync(api);

        var response = await team.Manager.PostAsync("/api/overtime-authorizations", Body(team.ManagerRecord, Today.AddDays(1), 60));

        (await response.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("overtime_authorization.self_authorization");
    }

    [Fact]
    public async Task Only_a_manager_with_the_employee_in_scope_authorizes_their_OT()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var other = await OvertimeTeam.CreateAsync(api);

        var outside = await other.Manager.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, Today.AddDays(1), 60));
        (await outside.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("overtime_authorization.employee_not_found");

        (await team.Employee.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, Today.AddDays(1), 60)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "an employee has no overtime.authorize");

        var created = await (await team.Manager.PostAsync("/api/overtime-authorizations", Body(team.EmployeeRecord, Today.AddDays(2), 60)))
            .ReadAsync<OvertimeAuthorizationDto>(HttpStatusCode.Created);
        (await other.Manager.GetAsync($"/api/overtime-authorizations/{created.PublicId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.Manager.PutAsync($"/api/overtime-authorizations/{created.PublicId}", new { authorizedMinutes = 240, reason = "Hijacked" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.Manager.PostAsync($"/api/overtime-authorizations/{created.PublicId}/cancel")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var unchanged = await (await team.Manager.GetAsync($"/api/overtime-authorizations/{created.PublicId}")).ReadAsync<OvertimeAuthorizationDto>();
        (unchanged.AuthorizedMinutes, unchanged.Status).Should().Be((60, created.Status), "the other manager changed nothing");
    }

    [Fact]
    public async Task Invalid_minutes_and_a_missing_reason_are_refused()
    {
        var team = await OvertimeTeam.CreateAsync(api);

        var response = await team.Manager.PostAsync(
            "/api/overtime-authorizations",
            new { employeeId = team.EmployeeRecord.PublicId, authorizationDate = Today.AddDays(1), authorizedMinutes = 0, reason = "" });

        (await response.ReadValidationErrorKeysAsync()).Should().Contain(["authorizedMinutes", "reason"]);
    }

    private static object Body(TestEmployee employee, DateOnly date, int minutes) =>
        new { employeeId = employee.PublicId, authorizationDate = date, authorizedMinutes = minutes, reason = "Shipment due" };
}
