using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Leave;
using Attendance.Domain.Leave;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Leave;

/// <summary>
/// BR-13 under load: the balance is reserved on submission, so applications fired at the same instant can't
/// both consume the same days. Each scenario runs several times, each with a team of its own, so the requests
/// really do overlap on the server (TestServer runs them in parallel).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LeaveConcurrencyApiTests(AttendanceApiFactory api)
{
    private const int Year = 2040;
    private const int Rounds = 5;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Of_two_overlapping_applications_fired_in_parallel_only_one_succeeds()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var team = await LeaveTeam.CreateAsync(api, Year, balanceDays: 10);

            // Monday to Wednesday and Tuesday to Thursday: two days in common, and the balance covers both.
            var responses = await Task.WhenAll(
                team.Employee.SubmitLeaveAsync(team.LeaveType, new DateOnly(Year, 3, 5), new DateOnly(Year, 3, 7)),
                team.Employee.SubmitLeaveAsync(team.LeaveType, new DateOnly(Year, 3, 6), new DateOnly(Year, 3, 8)));

            responses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict], $"round {round}");
            (await responses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ReadProblemCodeAsync(HttpStatusCode.Conflict))
                .Should().Be("leave.overlap");

            await AssertOnlyOneApplicationReservedAsync(team, expectedPending: 3);
        }
    }

    [Fact]
    public async Task Of_two_applications_that_together_exceed_the_balance_only_one_succeeds_even_without_overlap()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var team = await LeaveTeam.CreateAsync(api, Year, balanceDays: 3);

            // Two days each in different weeks, with three days available: either fits, both don't.
            var responses = await Task.WhenAll(
                team.Employee.SubmitLeaveAsync(team.LeaveType, new DateOnly(Year, 4, 2), new DateOnly(Year, 4, 3)),
                team.Employee.SubmitLeaveAsync(team.LeaveType, new DateOnly(Year, 4, 9), new DateOnly(Year, 4, 10)));

            responses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.BadRequest], $"round {round}");
            (await responses.Single(r => r.StatusCode == HttpStatusCode.BadRequest).ReadProblemCodeAsync(HttpStatusCode.BadRequest))
                .Should().Be("leave.insufficient_balance");

            await AssertOnlyOneApplicationReservedAsync(team, expectedPending: 2);
        }
    }

    [Fact]
    public async Task An_approval_racing_a_new_application_keeps_the_balance_consistent()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var team = await LeaveTeam.CreateAsync(api, Year, balanceDays: 4);
            var first = await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(Year, 5, 7), new DateOnly(Year, 5, 8));

            var responses = await Task.WhenAll(
                team.Manager.PostAsync($"/api/leave-applications/{first.PublicId}/approve"),
                team.Employee.SubmitLeaveAsync(team.LeaveType, new DateOnly(Year, 5, 14), new DateOnly(Year, 5, 15)));

            responses[0].StatusCode.Should().Be(HttpStatusCode.OK, $"round {round}");
            responses[1].StatusCode.Should().Be(HttpStatusCode.Created, $"round {round}");
            var balance = await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year);
            (balance.TakenDays, balance.PendingDays, balance.AvailableDays).Should().Be((2m, 2m, 0m), $"round {round}");
        }
    }

    private async Task AssertOnlyOneApplicationReservedAsync(LeaveTeam team, decimal expectedPending)
    {
        var applications = await api.QueryDbAsync(db => db.LeaveApplications.AsNoTracking()
            .Where(a => a.EmployeeId == team.EmployeeRecord.Id)
            .ToListAsync(Ct));
        applications.Should().ContainSingle().Which.Status.Should().Be(LeaveApplicationStatus.Pending);

        var balance = await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, Year);
        balance.PendingDays.Should().Be(expectedPending);
        balance.AvailableDays.Should().Be(balance.OpeningDays - expectedPending);

        var liveDays = await api.QueryDbAsync(db => db.LeaveApplicationDays.CountAsync(d => d.EmployeeId == team.EmployeeRecord.Id, Ct));
        liveDays.Should().Be((int)expectedPending);
    }
}
