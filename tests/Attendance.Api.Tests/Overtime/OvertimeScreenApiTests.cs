using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Overtime;
using Attendance.Domain.Common;
using Attendance.Domain.Overtime;
using Attendance.Shared.Paging;
using FluentAssertions;

namespace Attendance.Api.Tests.Overtime;

/// <summary>
/// The API the overtime screens added: the approvals inbox's Overtime tab (<c>awaitingMe</c>), screen 23's
/// "needs a decision" order with its department and search filters, and screen 17's bulk authorization. Record
/// dates are in the week of 21 September 2026; authorizations are relative to today in Asia/Dhaka.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OvertimeScreenApiTests(AttendanceApiFactory api)
{
    private static readonly DateOnly Monday = new(2026, 9, 21);
    private static DateOnly Today => BusinessTime.Today(DateTime.UtcNow);

    [Fact]
    public async Task The_inbox_lists_pending_OT_of_direct_reports_and_HR_gets_those_without_a_manager()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var karim = await api.CreateEmployeeAsync(team.Org, team.EmployeeRecord, firstName: "Karim", lastName: "Uddin");
        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), karim);
        var rafiqs = await RecordAsync(team.EmployeeRecord, Monday, 20, 0);
        var rafiqsDecided = await RecordAsync(team.EmployeeRecord, Monday.AddDays(1), 20, 0);
        var karims = await RecordAsync(karim, Monday, 20, 0);
        var nusrats = await RecordAsync(team.ManagerRecord, Monday, 20, 0);
        var farhanas = await RecordAsync(team.HrRecord, Monday, 20, 0);
        (await team.Manager.PostAsync($"/api/overtime-records/{rafiqsDecided.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Nusrat: her direct report's pending record only; not Karim (her report's report), not her own.
        var managers = await InboxAsync(team.Manager);
        managers.Should().Equal(rafiqs.PublicId);

        // Farhana (HR): Nusrat has no manager, so hers is HR's to decide; never Farhana's own (BR-09).
        var hrs = await InboxAsync(team.Hr);
        hrs.Should().Contain(nusrats.PublicId).And.NotContain([farhanas.PublicId, rafiqs.PublicId, karims.PublicId]);

        // Rafiq has no overtime.approve: an empty inbox, not a 403.
        (await InboxAsync(team.Employee)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_attention_order_puts_cap_breaches_first_then_pending_then_the_rest()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await team.Hr.CreateOvertimeRuleAsync(team.Org, dailyCap: 60);
        await api.WorkUntilAsync(team.EmployeeRecord, (Monday, 21, 0), (Monday.AddDays(1), 19, 0), (Monday.AddDays(2), 19, 0));
        await api.ProcessAsync(Monday, Monday.AddDays(2), team.EmployeeRecord);
        var records = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        var (overCap, pending, approved) = (records[0], records[1], records[2]);
        overCap.ExceedsDailyCap.Should().BeTrue();
        (await team.Manager.PostAsync($"/api/overtime-records/{approved.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);

        var byDate = await ListAsync(team.Hr, $"departmentId={team.Org.Department.PublicId}&fromDate=2026-09-21&toDate=2026-09-27");
        byDate.Should().Equal(approved.PublicId, pending.PublicId, overCap.PublicId);

        var attention = await ListAsync(team.Hr, $"departmentId={team.Org.Department.PublicId}&fromDate=2026-09-21&toDate=2026-09-27&order=Attention");
        attention.Should().Equal(overCap.PublicId, pending.PublicId, approved.PublicId);

        // Once HR releases the breach it still awaits its manager, so it joins the pending ones, oldest first.
        (await team.Hr.PostAsync($"/api/overtime-records/{overCap.PublicId}/override-cap", new { reason = "Shipment" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var after = await ListAsync(team.Hr, $"departmentId={team.Org.Department.PublicId}&fromDate=2026-09-21&toDate=2026-09-27&order=Attention");
        after.Should().Equal(overCap.PublicId, pending.PublicId, approved.PublicId);

        (await ListAsync(team.Hr, $"departmentId={team.Org.Department.PublicId}&search=Rafiq")).Should().HaveCount(3);
        (await ListAsync(team.Hr, $"departmentId={team.Org.Department.PublicId}&search=Nobody")).Should().BeEmpty();
    }

    [Fact]
    public async Task A_manager_authorizes_OT_for_several_reports_at_once_all_or_nothing()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var karim = await api.CreateEmployeeAsync(team.Org, team.ManagerRecord, firstName: "Karim", lastName: "Uddin");
        var salma = await api.CreateEmployeeAsync(team.Org, team.ManagerRecord, firstName: "Salma", lastName: "Begum");
        var tomorrow = Today.AddDays(1);

        var created = await (await team.Manager.PostAsync("/api/overtime-authorizations/bulk", Body(tomorrow, team.EmployeeRecord, karim)))
            .ReadAsync<List<OvertimeAuthorizationDto>>(HttpStatusCode.Created);
        created.Select(a => a.Employee.PublicId).Should().BeEquivalentTo([team.EmployeeRecord.PublicId, karim.PublicId]);
        created.Should().OnlyContain(a => a.AuthorizedMinutes == 120 && a.Status == OvertimeAuthorizationStatus.Authorized);

        // Rafiq already has one: the whole request is refused and Salma gets nothing either.
        var again = await team.Manager.PostAsync("/api/overtime-authorizations/bulk", Body(tomorrow, salma, team.EmployeeRecord));
        var problem = await again.ReadProblemAsync(HttpStatusCode.Conflict);
        problem.Extensions["code"]!.ToString().Should().Be("overtime_authorization.exists");
        problem.Detail.Should().Contain("Rafiq Islam");
        var salmas = await (await team.Manager.GetAsync($"/api/overtime-authorizations?employeeId={salma.PublicId}"))
            .ReadAsync<PagedResult<OvertimeAuthorizationDto>>();
        salmas.Items.Should().BeEmpty();

        var self = await team.Manager.PostAsync("/api/overtime-authorizations/bulk", Body(tomorrow, salma, team.ManagerRecord));
        (await self.ReadProblemCodeAsync(HttpStatusCode.Forbidden)).Should().Be("overtime_authorization.self_authorization");

        var other = await OvertimeTeam.CreateAsync(api);
        var outside = await team.Manager.PostAsync("/api/overtime-authorizations/bulk", Body(tomorrow, salma, other.EmployeeRecord));
        (await outside.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("overtime_authorization.employee_not_found");

        var past = await team.Manager.PostAsync("/api/overtime-authorizations/bulk", Body(Today.AddDays(-1), salma));
        (await past.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("overtime_authorization.past_date");

        (await (await team.Manager.PostAsync("/api/overtime-authorizations/bulk", Body(tomorrow))).ReadValidationErrorKeysAsync())
            .Should().Contain("employeeIds");
        (await team.Employee.PostAsync("/api/overtime-authorizations/bulk", Body(tomorrow, karim)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "authorizing needs overtime.authorize");
    }

    private static object Body(DateOnly date, params TestEmployee[] employees) => new
    {
        employeeIds = employees.Select(e => e.PublicId).ToArray(),
        authorizationDate = date,
        authorizedMinutes = 120,
        reason = "Export order",
    };

    private static async Task<List<Guid>> InboxAsync(ApiSession session) =>
        await ListAsync(session, "awaitingMe=true");

    private static async Task<List<Guid>> ListAsync(ApiSession session, string query)
    {
        var page = await (await session.GetAsync($"/api/overtime-records?{query}&pageSize=200")).ReadAsync<PagedResult<OvertimeRecordDto>>();
        return [.. page.Items.Select(r => r.PublicId)];
    }

    private async Task<OvertimeRecord> RecordAsync(TestEmployee employee, DateOnly date, int outHour, int outMinute)
    {
        await api.WorkUntilAsync(employee, (date, outHour, outMinute));
        await api.ProcessAsync(date, date, employee);
        return (await api.OvertimeRecordsAsync(employee)).Single(r => r.AttendanceDate == date);
    }
}
