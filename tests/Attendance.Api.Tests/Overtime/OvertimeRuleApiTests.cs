using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Overtime;
using Attendance.Domain.Scheduling;
using FluentAssertions;

namespace Attendance.Api.Tests.Overtime;

/// <summary>
/// OT rule CRUD (FR-5.1 to FR-5.5): effective-dated, per department with the company default as fallback, at most
/// one active rule per department, day type and date. Every rule is for a department of the test's own; the
/// seeded company defaults are only read.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OvertimeRuleApiTests(AttendanceApiFactory api)
{
    [Fact]
    public async Task HR_defines_a_department_rule_and_it_applies_before_the_company_default()
    {
        var team = await OvertimeTeam.CreateAsync(api);

        var rule = await team.Hr.CreateOvertimeRuleAsync(team.Org, multiplier: 1.75m, dailyCap: 180, monthlyCap: 2400, preApproval: true);

        rule.Department!.PublicId.Should().Be(team.Org.Department.PublicId);
        rule.Multiplier.Should().Be(1.75m);
        rule.RequiresPreApproval.Should().BeTrue();
        rule.DailyCapMinutes.Should().Be(180);
        rule.MonthlyCapMinutes.Should().Be(2400);
        rule.EffectiveTo.Should().BeNull();
        rule.IsActive.Should().BeTrue();

        var effective = await (await team.Employee.GetAsync($"/api/overtime-rules/effective?departmentId={team.Org.Department.PublicId}&date=2026-09-01"))
            .ReadAsync<List<EffectiveOvertimeRuleDto>>();
        effective.Should().HaveCount(3);
        effective.Single(e => e.DayType == DayType.Working).Should().Match<EffectiveOvertimeRuleDto>(e =>
            !e.IsCompanyDefault && e.Rule!.PublicId == rule.PublicId);
        effective.Single(e => e.DayType == DayType.WeeklyOff).Should().Match<EffectiveOvertimeRuleDto>(e =>
            e.IsCompanyDefault && e.Rule!.Department == null && e.Rule.Multiplier == 2.0m);
        effective.Single(e => e.DayType == DayType.Holiday).Rule!.Multiplier.Should().Be(2.5m);

        var listed = await (await team.Employee.GetAsync($"/api/overtime-rules?departmentId={team.Org.Department.PublicId}"))
            .ReadAsync<List<OvertimeRuleDto>>();
        listed.Select(r => r.PublicId).Should().Equal(rule.PublicId);
    }

    [Fact]
    public async Task Only_overtime_configure_changes_rules()
    {
        var team = await OvertimeTeam.CreateAsync(api);

        (await team.Manager.PostAsync("/api/overtime-rules", OvertimeApi.RuleBody(team.Org))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await team.Employee.PostAsync("/api/overtime-rules", OvertimeApi.RuleBody(team.Org))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_new_rule_from_a_date_ends_the_open_ended_rule_it_replaces()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var first = await team.Hr.CreateOvertimeRuleAsync(team.Org, from: new DateOnly(2026, 1, 1));

        var second = await team.Hr.CreateOvertimeRuleAsync(team.Org, multiplier: 2.0m, from: new DateOnly(2026, 7, 1));

        var ended = await (await team.Hr.GetAsync($"/api/overtime-rules/{first.PublicId}")).ReadAsync<OvertimeRuleDto>();
        ended.EffectiveTo.Should().Be(new DateOnly(2026, 6, 30));
        ended.Multiplier.Should().Be(1.5m, "only its end date changed");

        var june = await Effective(team, new DateOnly(2026, 6, 30));
        june.Rule!.PublicId.Should().Be(first.PublicId);
        var july = await Effective(team, new DateOnly(2026, 7, 1));
        july.Rule!.PublicId.Should().Be(second.PublicId);
    }

    [Fact]
    public async Task Two_active_rules_never_apply_to_the_same_department_day_type_and_date()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var first = await team.Hr.CreateOvertimeRuleAsync(team.Org, from: new DateOnly(2026, 1, 1), to: new DateOnly(2026, 12, 31));

        var overlapping = await team.Hr.PostAsync(
            "/api/overtime-rules", OvertimeApi.RuleBody(team.Org, from: new DateOnly(2026, 3, 1), to: new DateOnly(2026, 3, 31)));
        (await overlapping.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime_rule.overlap");

        // Another day type is a different rule.
        await team.Hr.CreateOvertimeRuleAsync(team.Org, DayType.Holiday, multiplier: 3.0m, from: new DateOnly(2026, 3, 1));

        // Retired, the first no longer blocks the dates; restored, it would overlap the second.
        (await team.Hr.PostAsync($"/api/overtime-rules/{first.PublicId}/deactivate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var march = await team.Hr.CreateOvertimeRuleAsync(team.Org, from: new DateOnly(2026, 3, 1), to: new DateOnly(2026, 3, 31));
        (await Effective(team, new DateOnly(2026, 2, 1))).IsCompanyDefault.Should().BeTrue("the retired rule no longer applies");
        (await Effective(team, new DateOnly(2026, 3, 15))).Rule!.PublicId.Should().Be(march.PublicId);

        var restore = await team.Hr.PostAsync($"/api/overtime-rules/{first.PublicId}/activate");
        (await restore.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime_rule.overlap");
    }

    [Fact]
    public async Task A_rule_not_yet_used_can_change_in_every_way()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var rule = await team.Hr.CreateOvertimeRuleAsync(team.Org);

        var updated = await (await team.Hr.PutAsync(
                $"/api/overtime-rules/{rule.PublicId}",
                OvertimeApi.RuleBody(team.Org, DayType.WeeklyOff, multiplier: 2.25m, preApproval: true, from: new DateOnly(2026, 2, 1), name: "Weekly off")))
            .ReadAsync<OvertimeRuleDto>();

        updated.DayType.Should().Be(DayType.WeeklyOff);
        updated.Multiplier.Should().Be(2.25m);
        updated.RequiresPreApproval.Should().BeTrue();
        updated.EffectiveFrom.Should().Be(new DateOnly(2026, 2, 1));
    }

    [Fact]
    public async Task Invalid_rules_are_refused()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var body = new
        {
            name = "",
            departmentId = team.Org.Department.PublicId,
            dayType = DayType.Working,
            multiplier = 0m,
            minimumMinutes = -1,
            roundingMinutes = 15,
            roundingMode = "Down",
            dailyCapMinutes = 0,
            monthlyCapMinutes = (int?)null,
            requiresPreApproval = false,
            effectiveFrom = new DateOnly(2026, 2, 1),
            effectiveTo = new DateOnly(2026, 1, 1),
        };

        var keys = await (await team.Hr.PostAsync("/api/overtime-rules", body)).ReadValidationErrorKeysAsync();

        keys.Should().Contain(["name", "multiplier", "minimumMinutes", "dailyCapMinutes", "effectiveTo"]);

        var unknownDepartment = await team.Hr.PostAsync("/api/overtime-rules", new
        {
            name = "x",
            departmentId = Guid.NewGuid(),
            dayType = DayType.Working,
            multiplier = 1.5m,
            minimumMinutes = 30,
            roundingMinutes = 15,
            roundingMode = "Down",
            requiresPreApproval = false,
            effectiveFrom = new DateOnly(2026, 1, 1),
        });
        (await unknownDepartment.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("overtime_rule.department_not_found");
    }

    private static async Task<EffectiveOvertimeRuleDto> Effective(OvertimeTeam team, DateOnly date) =>
        (await (await team.Hr.GetAsync($"/api/overtime-rules/effective?departmentId={team.Org.Department.PublicId}&date={date:yyyy-MM-dd}"))
            .ReadAsync<List<EffectiveOvertimeRuleDto>>())
        .Single(e => e.DayType == DayType.Working);
}
