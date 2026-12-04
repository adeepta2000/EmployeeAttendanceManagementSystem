using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Auditing;
using Attendance.Application.Notifications;
using Attendance.Application.Settings;
using Attendance.Domain.Notifications;
using Attendance.Domain.Settings;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;

namespace Attendance.Api.Tests.Settings;

/// <summary>
/// System settings (screen 36). Settings are company-wide in a shared database, so every test puts back what it
/// changed; the API tests run one at a time (one collection).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SystemSettingsApiTests(AttendanceApiFactory api)
{
    private const int Year = 2046;

    [Fact]
    public async Task Anyone_reads_the_settings_with_their_defaults_and_only_settings_write_changes_them()
    {
        using var employee = await api.SignInAsync(SystemRoles.Employee);
        var settings = await (await employee.GetAsync("/api/settings")).ReadAsync<SystemSettingsDto>();

        settings.TimeZone.Should().Be("Asia/Dhaka");
        settings.Settings.Select(s => s.Key).Should().Equal(SystemSettings.All.Select(d => d.Key));
        (await employee.PutAsync("/api/settings", new { values = new Dictionary<string, string> { [SystemSettings.Keys.DefaultGraceInMinutes] = "15" } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_bad_value_changes_nothing_and_a_good_one_is_saved_and_audited()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        try
        {
            var refused = await admin.PutAsync("/api/settings", new
            {
                values = new Dictionary<string, string>
                {
                    [SystemSettings.Keys.DefaultGraceInMinutes] = "15",
                    [SystemSettings.Keys.DefaultGraceOutMinutes] = "999",
                },
            });
            (await refused.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("settings.invalid_value");
            (await ValueAsync(admin, SystemSettings.Keys.DefaultGraceInMinutes)).Should().Be("10", "one bad value refuses them all");

            (await (await admin.PutAsync("/api/settings", new { values = new Dictionary<string, string> { ["nope"] = "1" } }))
                .ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("settings.unknown_key");

            var saved = await (await admin.PutAsync("/api/settings", new { values = new Dictionary<string, string> { [SystemSettings.Keys.DefaultGraceInMinutes] = " 15 " } }))
                .ReadAsync<SystemSettingsDto>();
            var grace = saved.Settings.Single(s => s.Key == SystemSettings.Keys.DefaultGraceInMinutes);
            (grace.Value, grace.IsDefault).Should().Be(("15", false));

            using var auditor = await api.SignInAsync(SystemRoles.HRManager);
            var entries = await (await auditor.GetAsync($"/api/audit-logs?entityName=AppSetting&entityId={SystemSettings.Keys.DefaultGraceInMinutes}"))
                .ReadAsync<PagedResult<AuditLogDto>>();
            entries.Items.Should().NotBeEmpty();
            entries.Items[0].NewValues!.Value.GetProperty("value").GetString().Should().Be("15");
        }
        finally
        {
            await ResetAsync(admin, SystemSettings.Keys.DefaultGraceInMinutes);
        }
    }

    [Fact]
    public async Task Turning_leave_emails_off_keeps_the_in_app_notification_and_sends_no_email()
    {
        using var admin = await api.SignInAsync(SystemRoles.Admin);
        try
        {
            await admin.PutAsync("/api/settings", new { values = new Dictionary<string, string> { [SystemSettings.Keys.EmailLeave] = "false" } });
            var team = await LeaveTeam.CreateAsync(api, Year);

            await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(Year, 3, 7), new DateOnly(Year, 3, 8));
            await api.DeliverNotificationsAsync();

            var list = await (await team.Manager.GetAsync("/api/notifications")).ReadAsync<NotificationListDto>();
            list.Notifications.Items.Should().ContainSingle(n => n.Type == NotificationType.LeaveSubmitted);
            api.NotificationEmails.SentTo(team.Manager.User.Email).Should().BeEmpty();
        }
        finally
        {
            await ResetAsync(admin, SystemSettings.Keys.EmailLeave);
        }
    }

    private static async Task<string> ValueAsync(ApiSession session, string key) =>
        (await (await session.GetAsync("/api/settings")).ReadAsync<SystemSettingsDto>()).Settings.Single(s => s.Key == key).Value;

    private static Task ResetAsync(ApiSession admin, string key) =>
        admin.PutAsync("/api/settings", new { values = new Dictionary<string, string> { [key] = SystemSettings.Find(key)!.DefaultValue } });
}
