using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Leave;
using Attendance.Application.Notifications;
using Attendance.Application.Processing;
using Attendance.Domain.Leave;
using Attendance.Domain.Notifications;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Notifications;

/// <summary>
/// Notifications (FR-11): the FR-11.2 triggers, written to the transactional outbox with the business change and
/// delivered by the outbox reader (in-app, and by email where FR-11.1 asks for it), and the in-app endpoints.
/// Leave dates are in 2044, OT and processing dates in the week of 28 September 2026.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class NotificationApiTests(AttendanceApiFactory api)
{
    private const int Year = 2044;
    private static readonly DateOnly From = new(Year, 3, 7);
    private static readonly DateOnly To = new(Year, 3, 8);
    private static readonly DateOnly OtMonday = new(2026, 9, 28);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_submitted_leave_reaches_the_manager_and_the_approval_reaches_the_applicant_in_app_and_by_email()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);

        await api.DeliverNotificationsAsync();

        var request = (await NotificationsAsync(team.Manager)).Should().ContainSingle(n => n.Type == NotificationType.LeaveSubmitted).Subject;
        request.Title.Should().Be("Leave request from Rafiq Islam");
        request.LinkUrl.Should().Be($"/approvals?tab=leave&selected={application.PublicId}");
        request.IsRead.Should().BeFalse();
        api.NotificationEmails.SentTo(team.Manager.User.Email).Should().ContainSingle(e => e.Subject == request.Title)
            .Which.TextBody.Should().Contain($"{AttendanceApiFactory.ClientBaseUrl}/approvals?tab=leave&selected={application.PublicId}");
        (await NotificationsAsync(team.Employee)).Should().BeEmpty("nobody is told about their own request");

        await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve", new { comment = "Enjoy" });
        await api.DeliverNotificationsAsync();

        var approved = (await NotificationsAsync(team.Employee)).Should().ContainSingle().Subject;
        (approved.Type, approved.Title, approved.LinkUrl).Should().Be((NotificationType.LeaveApproved, "Your leave is approved", "/leave/me"));
        api.NotificationEmails.SentTo(team.Employee.User.Email).Should().ContainSingle(e => e.Subject == "Your leave is approved");

        var messages = await OutboxMessagesAboutAsync(application.PublicId);
        messages.Select(m => (m.Type, m.Status)).Should().BeEquivalentTo(
            [("LeaveApplicationSubmitted", OutboxMessageStatus.Processed), ("LeaveApplicationDecided", OutboxMessageStatus.Processed)]);
    }

    [Fact]
    public async Task A_rejection_tells_the_applicant_why()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);

        await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/reject", new { comment = "Audit week" });
        await api.DeliverNotificationsAsync();

        var rejected = (await NotificationsAsync(team.Employee)).Should().ContainSingle().Subject;
        rejected.Type.Should().Be(NotificationType.LeaveRejected);
        rejected.Body.Should().EndWith("Reason: Audit week");
        api.NotificationEmails.SentTo(team.Employee.User.Email).Should().ContainSingle(e => e.Subject == "Your leave was not approved");
    }

    [Fact]
    public async Task After_the_managers_approval_HR_is_asked_and_the_applicant_hears_it_waits_for_HR()
    {
        var team = await LeaveTeam.CreateAsync(api, Year, requiresHrApproval: true);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);

        await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve");
        await api.DeliverNotificationsAsync();

        (await NotificationsAsync(team.Hr)).Should().ContainSingle(n =>
            n.Type == NotificationType.LeaveSubmitted && n.LinkUrl == $"/approvals?tab=leave&selected={application.PublicId}");
        var applicant = (await NotificationsAsync(team.Employee)).Should().ContainSingle().Subject;
        (applicant.Type, applicant.Title).Should().Be((NotificationType.LeaveApproved, "Your manager approved your leave"));
        api.NotificationEmails.SentTo(team.Employee.User.Email).Should().BeEmpty("only the final decision is emailed");
        (await NotificationsAsync(team.Manager)).Should().NotContain(n => n.Title.Contains("needs HR approval"),
            "the manager who approved isn't asked again");
    }

    [Fact]
    public async Task An_approval_the_database_rolls_back_leaves_no_outbox_message_and_sends_nothing()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var application = await team.Employee.ApplyAsync(team.LeaveType, From, To);
        await api.DeliverNotificationsAsync();

        // The approval's save fails inside SQL Server, after the application and balance updates were sent: a test-only
        // trigger on the approval trail throws, so the whole transaction rolls back.
        await api.QueryDbAsync(db => db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER TR_Test_FailLeaveApprovals ON LeaveApprovals AFTER INSERT AS
            BEGIN
                THROW 51999, 'Injected by the tests: the approval fails in the database.', 1;
            END
            """, Ct));
        try
        {
            var response = await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve");
            response.IsSuccessStatusCode.Should().BeFalse();
        }
        finally
        {
            await api.QueryDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER TR_Test_FailLeaveApprovals", Ct));
        }

        await api.DeliverNotificationsAsync();

        var stored = await (await team.Manager.GetAsync($"/api/leave-applications/{application.PublicId}")).ReadAsync<LeaveApplicationDto>();
        stored.Status.Should().Be(LeaveApplicationStatus.Pending, "the approval was rolled back");
        (await OutboxMessagesAboutAsync(application.PublicId)).Select(m => m.Type).Should().Equal(["LeaveApplicationSubmitted"],
            "the decision's message was in the rolled-back transaction");
        (await NotificationsAsync(team.Employee)).Should().BeEmpty();
        api.NotificationEmails.SentTo(team.Employee.User.Email).Should().BeEmpty();

        // The retry commits, and then the applicant hears of it.
        (await team.Manager.PostAsync($"/api/leave-applications/{application.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
        await api.DeliverNotificationsAsync();
        (await NotificationsAsync(team.Employee)).Should().ContainSingle(n => n.Type == NotificationType.LeaveApproved);
    }

    [Fact]
    public async Task A_raised_regularization_reaches_the_manager()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        var request = await team.Employee.RaiseRegularizationAsync(new DateOnly(2026, 9, 29));

        await api.DeliverNotificationsAsync();

        var notice = (await NotificationsAsync(team.Manager)).Should().ContainSingle().Subject;
        (notice.Type, notice.Title, notice.LinkUrl).Should().Be((
            NotificationType.RegularizationRaised,
            "Attendance correction from Rafiq Islam",
            $"/approvals?tab=regularization&selected={request.PublicId}"));
        api.NotificationEmails.SentTo(team.Manager.User.Email).Should().ContainSingle();
    }

    [Fact]
    public async Task Processing_that_writes_OT_sends_the_manager_one_digest_not_one_per_day()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await api.WorkUntilAsync(team.EmployeeRecord, (OtMonday, 20, 0), (OtMonday.AddDays(1), 20, 0));

        await api.ProcessAsync(OtMonday, OtMonday.AddDays(1), team.EmployeeRecord);
        await api.DeliverNotificationsAsync();

        var digest = (await NotificationsAsync(team.Manager)).Should().ContainSingle().Subject;
        (digest.Type, digest.Title, digest.Body, digest.LinkUrl).Should().Be((
            NotificationType.OvertimePendingApproval,
            "2 overtime days wait for your approval",
            "Rafiq Islam (2 days).",
            "/approvals?tab=overtime"));

        // Reprocessing the same punches changes nothing, so nobody is told again.
        await api.ProcessAsync(OtMonday, OtMonday.AddDays(1), team.EmployeeRecord);
        await api.DeliverNotificationsAsync();
        (await NotificationsAsync(team.Manager)).Should().ContainSingle();
    }

    [Fact]
    public async Task Whoever_starts_a_processing_run_hears_how_it_ended()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var queued = await (await team.Hr.PostAsync("/api/attendance/processing", new
        {
            fromDate = OtMonday,
            toDate = OtMonday.AddDays(2),
            departmentId = team.Org.Department.PublicId,
        })).ReadAsync<AttendanceProcessingQueuedDto>(HttpStatusCode.Accepted);

        await api.DrainBackgroundWorkAsync();
        await api.DeliverNotificationsAsync();

        var finished = (await NotificationsAsync(team.Hr)).Should().ContainSingle(n => n.Type == NotificationType.ProcessingCompleted).Subject;
        finished.Title.Should().Be("Attendance processing finished");
        finished.LinkUrl.Should().Be($"/attendance/processing?run={queued.RunId}");
        finished.Body.Should().Contain("9 employee-days processed");
    }

    [Fact]
    public async Task The_bell_counts_unread_and_a_user_reads_only_their_own()
    {
        var team = await LeaveTeam.CreateAsync(api, Year);
        await team.Employee.ApplyAsync(team.LeaveType, From, From);
        await team.Employee.ApplyAsync(team.LeaveType, To, To);
        await team.Employee.RaiseRegularizationAsync(new DateOnly(2026, 9, 29));
        await api.DeliverNotificationsAsync();

        (await UnreadAsync(team.Manager)).Should().Be(3);
        var first = (await NotificationsAsync(team.Manager))[0];

        (await team.Employee.PostAsync($"/api/notifications/{first.Id}/read")).StatusCode.Should().Be(HttpStatusCode.NotFound,
            "someone else's notification is not found, not forbidden");
        var read = await (await team.Manager.PostAsync($"/api/notifications/{first.Id}/read")).ReadAsync<NotificationDto>();
        read.IsRead.Should().BeTrue();
        (await UnreadAsync(team.Manager)).Should().Be(2);

        var after = await (await team.Manager.PostAsync("/api/notifications/read-all")).ReadAsync<UnreadNotificationCountDto>();
        after.UnreadCount.Should().Be(0);
        (await UnreadAsync(team.Manager)).Should().Be(0);
        (await (await team.Manager.GetAsync("/api/notifications?unreadOnly=true")).ReadAsync<NotificationListDto>())
            .Notifications.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task The_endpoints_need_a_signed_in_user()
    {
        using var client = api.CreateApiClient();

        (await client.GetAsync("/api/notifications/unread-count", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsync("/api/notifications/read-all", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    private static async Task<IReadOnlyList<NotificationDto>> NotificationsAsync(ApiSession session) =>
        (await (await session.GetAsync("/api/notifications?pageSize=100")).ReadAsync<NotificationListDto>()).Notifications.Items;

    private static async Task<int> UnreadAsync(ApiSession session) =>
        (await (await session.GetAsync("/api/notifications/unread-count")).ReadAsync<UnreadNotificationCountDto>()).UnreadCount;

    private Task<List<OutboxMessage>> OutboxMessagesAboutAsync(Guid publicId)
    {
        var key = publicId.ToString();
        return api.QueryDbAsync(db => db.OutboxMessages.AsNoTracking().Where(m => m.Payload.Contains(key)).OrderBy(m => m.Id).ToListAsync(Ct));
    }
}
