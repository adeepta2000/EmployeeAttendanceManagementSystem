using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Overtime;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Overtime;

/// <summary>
/// OT records written by attendance processing (spec §2.7, FR-5): one per employee-date with OT that counts, the
/// rule resolved per department with the company default as fallback, both OT modes (FR-5.5), the caps flagged
/// and never truncated (BR-07, FR-5.4), and rules never rewriting history. Every test has an org of its own;
/// the dates are Monday 7 to Friday 11 September 2026, which have no holidays. A 09:00–18:00 shift's punch
/// window ends at 22:00.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OvertimeProcessingApiTests(AttendanceApiFactory api)
{
    private static readonly DateOnly Monday = new(2026, 9, 7);
    private static readonly DateOnly Tuesday = Monday.AddDays(1);
    private static readonly DateOnly Wednesday = Monday.AddDays(2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Auto_mode_writes_one_record_per_day_with_OT_and_a_second_run_changes_nothing()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var rule = await team.Hr.CreateOvertimeRuleAsync(team.Org);
        await api.WorkUntilAsync(team.EmployeeRecord, (Monday, 18, 10), (Tuesday, 20, 0), (Wednesday, 21, 0));

        await api.ProcessAsync(Monday, Wednesday, team.EmployeeRecord);

        var records = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        records.Select(r => r.AttendanceDate).Should().Equal(Tuesday, Wednesday);

        var (tuesday, wednesday) = (records[0], records[1]);
        tuesday.RawOtMinutes.Should().Be(90, "OT from 18:30 to 20:00");
        tuesday.PunchedOtMinutes.Should().Be(90);
        tuesday.AuthorizedMinutes.Should().BeNull("auto-calculated mode");
        tuesday.AppliedMultiplier.Should().Be(1.5m);
        tuesday.EquivalentMinutes.Should().Be(135, "RawOtMinutes × AppliedMultiplier, persisted");
        tuesday.DayType.Should().Be(DayType.Working);
        tuesday.Status.Should().Be(OvertimeRecordStatus.Pending);
        wednesday.RawOtMinutes.Should().Be(150);
        wednesday.EquivalentMinutes.Should().Be(225);

        var ruleId = await api.QueryDbAsync(db => db.OvertimeRules.Where(r => r.PublicId == rule.PublicId).Select(r => r.Id).SingleAsync(Ct));
        records.Should().AllSatisfy(r => r.OvertimeRuleId.Should().Be(ruleId));

        var daily = await api.DailyRowsAsync(team.EmployeeRecord);
        tuesday.AttendanceDailyId.Should().Be(daily.Single(d => d.AttendanceDate == Tuesday).Id);
        daily.Select(d => d.OtMinutes).Should().Equal(0, 90, 150);

        await api.ProcessAsync(Monday, Wednesday, team.EmployeeRecord);

        var again = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        again.Select(r => (r.Id, r.RawOtMinutes, r.EquivalentMinutes, r.Status, r.UpdatedAt))
            .Should().Equal(records.Select(r => (r.Id, r.RawOtMinutes, r.EquivalentMinutes, r.Status, r.UpdatedAt)), "processing is idempotent (FR-4.5)");
        again.Should().AllSatisfy(r => r.UpdatedAt.Should().BeNull());
    }

    [Fact]
    public async Task A_department_without_its_own_rule_falls_back_to_the_company_default()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await api.WorkUntilAsync(team.EmployeeRecord, (Tuesday, 20, 0));

        await api.ProcessAsync(Tuesday, Tuesday, team.EmployeeRecord);

        var record = (await api.OvertimeRecordsAsync(team.EmployeeRecord)).Single();
        var rule = await api.QueryDbAsync(db => db.OvertimeRules.AsNoTracking().SingleAsync(r => r.Id == record.OvertimeRuleId, Ct));
        rule.DepartmentId.Should().BeNull("the seeded company-wide default");
        rule.DayType.Should().Be(DayType.Working);
        record.RawOtMinutes.Should().Be(90);
        record.AppliedMultiplier.Should().Be(1.5m);
    }

    [Fact]
    public async Task A_day_above_the_daily_cap_is_recorded_in_full_and_flagged_BR07()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await team.Hr.CreateOvertimeRuleAsync(team.Org, dailyCap: 60);
        await api.WorkUntilAsync(team.EmployeeRecord, (Tuesday, 21, 0), (Wednesday, 19, 30));

        await api.ProcessAsync(Tuesday, Wednesday, team.EmployeeRecord);

        var records = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        records[0].RawOtMinutes.Should().Be(150, "never silently truncated to the 60-minute cap");
        records[0].EquivalentMinutes.Should().Be(225);
        records[0].ExceedsDailyCap.Should().BeTrue();
        records[1].RawOtMinutes.Should().Be(60);
        records[1].ExceedsDailyCap.Should().BeFalse("exactly at the cap is within it");
    }

    [Fact]
    public async Task Days_past_the_monthly_cap_are_flagged_and_a_rejection_brings_the_month_back_under_it()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await team.Hr.CreateOvertimeRuleAsync(team.Org, monthlyCap: 200);
        await api.WorkUntilAsync(team.EmployeeRecord, (Monday, 20, 0), (Tuesday, 20, 0), (Wednesday, 20, 0));

        // Wednesday alone first: the monthly total still counts Monday and Tuesday once they are processed.
        await api.ProcessAsync(Wednesday, Wednesday, team.EmployeeRecord);
        (await api.OvertimeRecordsAsync(team.EmployeeRecord)).Single().ExceedsMonthlyCap.Should().BeFalse();

        await api.ProcessAsync(Monday, Tuesday, team.EmployeeRecord);

        var records = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        records.Select(r => r.RawOtMinutes).Should().Equal(90, 90, 90);
        records.Select(r => r.ExceedsMonthlyCap).Should().Equal(false, false, true);
        records[2].RawOtMinutes.Should().Be(90, "recorded in full: only 20 minutes were left under the cap");

        var monday = await team.Manager.PostAsync($"/api/overtime-records/{records[0].PublicId}/reject", new { comment = "Not needed" });
        monday.StatusCode.Should().Be(HttpStatusCode.OK);

        (await api.OvertimeRecordsAsync(team.EmployeeRecord)).Select(r => r.ExceedsMonthlyCap)
            .Should().Equal([false, false, false], "rejected OT isn't paid, so the month is back under 200 minutes");
    }

    [Fact]
    public async Task Pre_approved_mode_counts_only_authorized_minutes_and_nothing_without_an_authorization()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        await team.Hr.CreateOvertimeRuleAsync(team.Org, preApproval: true);
        await api.WorkUntilAsync(team.EmployeeRecord, (Monday, 20, 30), (Tuesday, 20, 30), (Wednesday, 19, 0));
        await api.AuthorizeOvertimeAsync(team.EmployeeRecord, team.ManagerRecord, Monday, 60);
        await api.AuthorizeOvertimeAsync(team.EmployeeRecord, team.ManagerRecord, Wednesday, 240);

        await api.ProcessAsync(Monday, Wednesday, team.EmployeeRecord);

        var records = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        records.Select(r => r.AttendanceDate).Should().Equal([Monday, Wednesday], "Tuesday had no authorization, so no OT counts");

        records[0].PunchedOtMinutes.Should().Be(120);
        records[0].AuthorizedMinutes.Should().Be(60);
        records[0].RawOtMinutes.Should().Be(60, "authorized minutes less than worked: only the authorized ones count");
        records[0].EquivalentMinutes.Should().Be(90);
        records[1].RawOtMinutes.Should().Be(30, "an authorization never adds minutes the punches don't show (BR-05)");

        var daily = await api.DailyRowsAsync(team.EmployeeRecord);
        daily.Select(d => d.OtMinutes).Should().Equal(60, 0, 30);

        // Cancelling Monday's authorization (as if before the day) takes its OT away on the next run.
        await api.QueryDbAsync(async db =>
        {
            var authorization = await db.OvertimeAuthorizations
                .Include(a => a.RequestedBy)
                .SingleAsync(a => a.EmployeeId == team.EmployeeRecord.Id && a.AuthorizationDate == Monday, Ct);
            authorization.Cancel(authorization.RequestedBy, DateTime.UtcNow, today: Monday);
            return await db.SaveChangesAsync(Ct);
        });
        await api.ProcessAsync(Monday, Monday, team.EmployeeRecord);

        var monday = (await api.OvertimeRecordsAsync(team.EmployeeRecord)).Single(r => r.AttendanceDate == Monday);
        monday.IsDeleted.Should().BeTrue();
        (await team.Hr.GetAsync($"/api/overtime-records/{monday.PublicId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_record_keeps_the_rule_it_was_calculated_with_and_rules_in_use_are_never_rewritten()
    {
        var team = await OvertimeTeam.CreateAsync(api);
        var original = await team.Hr.CreateOvertimeRuleAsync(team.Org, name: "Sewing 2026");
        await api.WorkUntilAsync(team.EmployeeRecord, (Tuesday, 20, 0), (Wednesday, 20, 0));
        await api.ProcessAsync(Tuesday, Tuesday, team.EmployeeRecord);

        // The terms of a rule in use can't change; its name can.
        var changeTerms = await team.Hr.PutAsync($"/api/overtime-rules/{original.PublicId}", OvertimeApi.RuleBody(team.Org, multiplier: 2.0m, name: "Sewing 2026"));
        (await changeTerms.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime_rule.in_use");
        var rename = await team.Hr.PutAsync($"/api/overtime-rules/{original.PublicId}", OvertimeApi.RuleBody(team.Org, name: "Sewing (old terms)"));
        (await rename.ReadAsync<OvertimeRuleDto>()).Name.Should().Be("Sewing (old terms)");

        // Nor can its end move before a date it was used on, or a replacement start on such a date.
        var endEarly = await team.Hr.PutAsync(
            $"/api/overtime-rules/{original.PublicId}", OvertimeApi.RuleBody(team.Org, name: "Sewing (old terms)", to: Monday));
        (await endEarly.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime_rule.history");
        var replaceTooEarly = await team.Hr.PostAsync("/api/overtime-rules", OvertimeApi.RuleBody(team.Org, multiplier: 2.0m, from: Tuesday));
        (await replaceTooEarly.ReadProblemCodeAsync(HttpStatusCode.Conflict)).Should().Be("overtime_rule.history");

        // A replacement from Wednesday ends the original on Tuesday.
        var replacement = await team.Hr.CreateOvertimeRuleAsync(team.Org, multiplier: 2.0m, from: Wednesday, name: "Sewing from 9 Sep");
        (await (await team.Hr.GetAsync($"/api/overtime-rules/{original.PublicId}")).ReadAsync<OvertimeRuleDto>())
            .EffectiveTo.Should().Be(Tuesday);

        await api.ProcessAsync(Tuesday, Wednesday, team.EmployeeRecord);

        var records = await api.OvertimeRecordsAsync(team.EmployeeRecord);
        records[0].AppliedMultiplier.Should().Be(1.5m, "Tuesday keeps the rule it was calculated with");
        records[0].UpdatedAt.Should().BeNull("reprocessing Tuesday rewrote nothing");
        records[1].AppliedMultiplier.Should().Be(2.0m);
        records[1].EquivalentMinutes.Should().Be(180);

        var replacementId = await api.QueryDbAsync(db => db.OvertimeRules.Where(r => r.PublicId == replacement.PublicId).Select(r => r.Id).SingleAsync(Ct));
        records[1].OvertimeRuleId.Should().Be(replacementId);
    }
}
