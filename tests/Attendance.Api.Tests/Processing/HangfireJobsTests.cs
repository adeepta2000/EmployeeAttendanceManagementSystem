using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Processing;
using Attendance.Domain.Common;
using Attendance.Infrastructure.Jobs;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Attendance.Api.Tests.Processing;

/// <summary>The API with its Hangfire server running, on a database of its own (the shared factory turns Hangfire off).</summary>
public sealed class HangfireApiFactory : AttendanceApiFactory
{
    protected override void ConfigureSettings(IWebHostBuilder builder) => builder.UseSetting("Jobs:Enabled", "true");
}

/// <summary>
/// The real job wiring (FR-4.4): startup schedules the nightly run in Asia/Dhaka time, and a manual run goes
/// through Hangfire's SQL Server storage and is executed by its server.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class HangfireJobsTests(HangfireApiFactory api) : IClassFixture<HangfireApiFactory>
{
    private static readonly DateOnly Monday = new(2026, 10, 5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Startup_schedules_the_nightly_run_at_01_00_Asia_Dhaka()
    {
        using var connection = api.Services.GetRequiredService<JobStorage>().GetConnection();

        var nightly = connection.GetRecurringJobs([AttendanceProcessingJob.NightlyJobId]).Should().ContainSingle().Subject;

        nightly.Cron.Should().Be("0 1 * * *");
        nightly.TimeZoneId.Should().Be(BusinessTime.Zone.Id);
        nightly.Job.Type.Should().Be<AttendanceProcessingJob>();
        nightly.Job.Method.Name.Should().Be(nameof(AttendanceProcessingJob.RunNightlyAsync));

        // FR-11: the notification outbox's reader runs every minute.
        var outbox = connection.GetRecurringJobs([NotificationOutboxJob.RecurringJobId]).Should().ContainSingle().Subject;
        outbox.Cron.Should().Be(Cron.Minutely());
        outbox.Job.Type.Should().Be<NotificationOutboxJob>();
    }

    [Fact]
    public async Task A_manual_run_is_a_Hangfire_job_that_the_server_runs()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        var hr = await api.SignInAsync(SystemRoles.HROfficer);

        var queued = await (await hr.PostAsync("/api/attendance/processing", new
        {
            fromDate = Monday,
            toDate = Monday.AddDays(1),
            employeeIds = new[] { employee.PublicId },
        })).ReadAsync<AttendanceProcessingQueuedDto>(HttpStatusCode.Accepted);

        var monitoring = api.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
        var deadline = DateTime.UtcNow.AddSeconds(60);
        string? state;
        do
        {
            await Task.Delay(250, Ct);
            state = monitoring.JobDetails(queued.JobId)?.History.FirstOrDefault()?.StateName;
        }
        while (state != SucceededState.StateName && state != FailedState.StateName && DateTime.UtcNow < deadline);

        state.Should().Be(SucceededState.StateName);
        (await api.DailyRowsAsync(employee)).Should().HaveCount(2);
    }
}
