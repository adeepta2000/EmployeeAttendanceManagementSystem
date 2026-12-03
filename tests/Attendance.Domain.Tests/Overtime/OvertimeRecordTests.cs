using Attendance.Domain.Common;
using Attendance.Domain.Notifications;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Domain.Tests.Capture;
using FluentAssertions;

namespace Attendance.Domain.Tests.Overtime;

internal static class OvertimeTestData
{
    /// <summary>Sets the internal ID, as the database would.</summary>
    public static T WithId<T>(T entity, long id)
        where T : BaseEntity
    {
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(entity, id);
        return entity;
    }

    public static readonly OvertimeTerms Working = new(1.5m, 30, 15, OvertimeRoundingMode.Down, DailyCapMinutes: 240, MonthlyCapMinutes: 600);
}

/// <summary>
/// The OT record (spec §3.2): manager approval (FR-5.6) with BR-09, the cap flags and HR's override (BR-07), what
/// reprocessing does to a decision, and when a record may enter the payroll export.
/// </summary>
public sealed class OvertimeRecordTests
{
    private static readonly DateOnly Date = new(2026, 11, 2);
    private static readonly DateTime Now = new(2026, 11, 3, 6, 0, 0, DateTimeKind.Utc);

    private const long EmployeeId = 7;

    [Fact]
    public void A_new_record_is_pending_and_not_ready_for_payroll()
    {
        var record = Record(Outcome(120));

        record.Status.Should().Be(OvertimeRecordStatus.Pending);
        record.RawOtMinutes.Should().Be(120);
        record.EquivalentMinutes.Should().Be(180);
        record.ApprovedOtMinutes.Should().BeNull();
        record.IsPayrollReady.Should().BeFalse("FR-5.6: OT needs manager approval before the payroll export");
    }

    [Fact]
    public void An_approved_record_within_its_caps_is_ready_for_payroll()
    {
        var record = Record(Outcome(120));

        record.Approve(Manager, Now, "Line 3 changeover");

        record.Status.Should().Be(OvertimeRecordStatus.Approved);
        record.ApprovedOtMinutes.Should().Be(120);
        record.ApproverId.Should().Be(Manager.Id);
        record.ApprovedAtUtc.Should().Be(Now);
        record.ApproverComment.Should().Be("Line 3 changeover");
        record.IsPayrollReady.Should().BeTrue();
    }

    [Fact]
    public void Nobody_approves_or_rejects_their_own_OT_BR09()
    {
        var record = Record(Outcome(120));
        var self = CaptureTestData.Employee(EmployeeId);

        record.Invoking(r => r.Approve(self, Now, null)).Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
        record.Invoking(r => r.Reject(self, Now, "no")).Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
        record.Status.Should().Be(OvertimeRecordStatus.Pending);
    }

    [Fact]
    public void A_rejection_says_why_and_a_decided_record_cant_be_decided_again()
    {
        var record = Record(Outcome(120));

        record.Invoking(r => r.Reject(Manager, Now, " ")).Should().Throw<ArgumentException>();
        record.Reject(Manager, Now, "Not requested");

        record.Status.Should().Be(OvertimeRecordStatus.Rejected);
        record.ApprovedOtMinutes.Should().BeNull();
        record.Invoking(r => r.Approve(Manager, Now, null)).Should().Throw<InvalidOperationException>();
    }

    // ---- Daily cap and HR's override (BR-07) ------------------------------------------------------------

    [Fact]
    public void An_approved_record_above_the_daily_cap_is_held_back_from_payroll_until_HR_overrides_it()
    {
        var record = Record(Outcome(270, exceedsDailyCap: true));

        record.Approve(Manager, Now, null);

        record.RawOtMinutes.Should().Be(270, "recorded in full");
        record.ExceedsCap.Should().BeTrue();
        record.IsPayrollReady.Should().BeFalse("BR-07: blocked from the payroll export until HR overrides it");

        record.OverrideCap(Hr, Now, "Rush order for the export shipment");

        record.IsCapOverridden.Should().BeTrue();
        record.OverrideReason.Should().Be("Rush order for the export shipment");
        record.CapOverriddenById.Should().Be(Hr.Id);
        record.RawOtMinutes.Should().Be(270, "the override releases the minutes; it never truncates them");
        record.IsPayrollReady.Should().BeTrue();
    }

    [Fact]
    public void An_override_needs_a_reason_a_cap_to_exceed_and_someone_other_than_the_employee()
    {
        var flagged = Record(Outcome(270, exceedsDailyCap: true));

        flagged.Invoking(r => r.OverrideCap(Hr, Now, "")).Should().Throw<ArgumentException>();
        flagged.Invoking(r => r.OverrideCap(CaptureTestData.Employee(EmployeeId), Now, "mine"))
            .Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
        Record(Outcome(120)).Invoking(r => r.OverrideCap(Hr, Now, "why not")).Should().Throw<InvalidOperationException>();

        flagged.OverrideCap(Hr, Now, "Agreed with the plant head");
        flagged.Invoking(r => r.OverrideCap(Hr, Now, "again")).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void HR_may_release_before_the_manager_approves_and_payroll_still_waits_for_the_approval()
    {
        var record = Record(Outcome(270, exceedsDailyCap: true));

        record.OverrideCap(Hr, Now, "Agreed in advance");
        record.IsPayrollReady.Should().BeFalse();

        record.Approve(Manager, Now, null);
        record.IsPayrollReady.Should().BeTrue();
    }

    // ---- Reprocessing -----------------------------------------------------------------------------------

    [Fact]
    public void Reprocessing_with_the_same_values_changes_nothing()
    {
        var record = Record(Outcome(120));
        record.Approve(Manager, Now, null);

        record.Apply(Outcome(120)).Should().BeFalse();
        record.Status.Should().Be(OvertimeRecordStatus.Approved);
    }

    [Fact]
    public void Reprocessing_that_changes_the_minutes_sends_an_approved_record_back_for_approval()
    {
        var record = Record(Outcome(270, exceedsDailyCap: true));
        record.Approve(Manager, Now, null);
        record.OverrideCap(Hr, Now, "Rush order");

        record.Apply(Outcome(300, exceedsDailyCap: true)).Should().BeTrue();

        record.RawOtMinutes.Should().Be(300);
        record.Status.Should().Be(OvertimeRecordStatus.Pending, "the manager approved 270 minutes, not 300");
        record.ApprovedOtMinutes.Should().BeNull();
        record.ApproverId.Should().BeNull();
        record.IsCapOverridden.Should().BeFalse("the override was for 270 minutes too");
    }

    [Fact]
    public void A_record_whose_day_no_longer_has_OT_is_removed_and_restored_as_pending_when_it_has_some_again()
    {
        var record = Record(Outcome(120));
        record.Approve(Manager, Now, null);

        record.Remove().Should().BeTrue();
        record.IsPayrollReady.Should().BeFalse();
        record.Remove().Should().BeFalse();

        record.Apply(Outcome(120)).Should().BeTrue();
        record.IsDeleted.Should().BeFalse();
        record.Status.Should().Be(OvertimeRecordStatus.Pending);
    }

    [Fact]
    public void A_record_never_counts_more_than_the_punches_show_BR05()
    {
        var invalid = new OvertimeOutcome(1, DayType.Working, PunchedOtMinutes: 60, AuthorizedMinutes: 120, RawOtMinutes: 120, 1.5m, false);

        FluentActions.Invoking(() => Record(invalid)).Should().Throw<ArgumentException>();
    }

    // ---- Monthly cap (FR-5.4) ---------------------------------------------------------------------------

    [Fact]
    public void Days_past_the_monthly_cap_are_flagged_and_recorded_in_full()
    {
        // A 600-minute monthly cap: 240 + 240 = 480, then 180 takes the month to 660.
        var first = Record(Outcome(240), Date);
        var second = Record(Outcome(240), Date.AddDays(1));
        var third = Record(Outcome(180), Date.AddDays(2));
        var fourth = Record(Outcome(60), Date.AddDays(3));

        var changed = OvertimeMonthlyCap.Apply([third, first, fourth, second], _ => 600);

        changed.Should().Be(2);
        first.ExceedsMonthlyCap.Should().BeFalse();
        second.ExceedsMonthlyCap.Should().BeFalse();
        third.ExceedsMonthlyCap.Should().BeTrue("the running total passes 600 on this day");
        fourth.ExceedsMonthlyCap.Should().BeTrue("and stays past it");
        third.RawOtMinutes.Should().Be(180, "never truncated to the 120 minutes left under the cap");
        third.IsPayrollReady.Should().BeFalse();
    }

    [Fact]
    public void A_running_total_exactly_at_the_monthly_cap_is_not_flagged()
    {
        var days = OvertimeMonthlyCap.FindExceeding(
        [
            new(Date, 300, 600),
            new(Date.AddDays(1), 300, 600),
        ]);

        days.Should().BeEmpty();
    }

    [Fact]
    public void Each_calendar_month_has_its_own_total()
    {
        var lastOfOctober = new DateOnly(2026, 10, 31);
        var firstOfNovember = new DateOnly(2026, 11, 1);

        var days = OvertimeMonthlyCap.FindExceeding(
        [
            new(lastOfOctober, 500, 600),
            new(firstOfNovember, 500, 600),
        ]);

        days.Should().BeEmpty();
    }

    [Fact]
    public void Rejected_OT_stops_counting_towards_the_monthly_cap()
    {
        var first = Record(Outcome(400), Date);
        var second = Record(Outcome(400), Date.AddDays(1));
        OvertimeMonthlyCap.Apply([first, second], _ => 600);
        second.ExceedsMonthlyCap.Should().BeTrue();

        first.Reject(Manager, Now, "Not authorized");
        OvertimeMonthlyCap.Apply([first, second], _ => 600);

        second.ExceedsMonthlyCap.Should().BeFalse("only 400 minutes that will be paid remain in the month");
        first.ExceedsMonthlyCap.Should().BeFalse();
    }

    [Fact]
    public void A_change_in_the_monthly_flag_clears_HRs_override()
    {
        var record = Record(Outcome(400), Date.AddDays(1));
        OvertimeMonthlyCap.Apply([Record(Outcome(400), Date), record], _ => 600);
        record.OverrideCap(Hr, Now, "Peak season");

        record.SetExceedsMonthlyCap(false).Should().BeTrue();

        record.IsCapOverridden.Should().BeFalse("an override is for the cap situation HR saw");
    }

    [Fact]
    public void A_day_without_a_monthly_cap_is_never_flagged()
    {
        OvertimeMonthlyCap.FindExceeding([new(Date, 5000, null)]).Should().BeEmpty();
    }

    [Fact]
    public void The_manager_hears_of_a_record_once_while_it_waits_and_again_when_reprocessing_reopens_it_FR_11_2()
    {
        var record = Record(Outcome(120));
        record.DomainEvents.Should().ContainSingle().Which.Should().Be(new OvertimeAwaitingApproval(record.PublicId));
        record.ClearDomainEvents();

        record.Apply(Outcome(150)).Should().BeTrue();
        record.DomainEvents.Should().BeEmpty("still pending: the manager was already told");

        record.Approve(Manager, Now, null);
        record.Apply(Outcome(180)).Should().BeTrue();
        record.Status.Should().Be(OvertimeRecordStatus.Pending);
        record.DomainEvents.Should().ContainSingle("the decision was reset, so it waits again");
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    private static readonly Domain.Organization.Employee Manager = CaptureTestData.Employee(2, "Nusrat");
    private static readonly Domain.Organization.Employee Hr = CaptureTestData.Employee(3, "Farhana");

    private static OvertimeOutcome Outcome(int minutes, bool exceedsDailyCap = false) =>
        new(1, DayType.Working, minutes, null, minutes, 1.5m, exceedsDailyCap);

    private static OvertimeRecord Record(OvertimeOutcome outcome, DateOnly? date = null)
    {
        var day = new AttendanceResult(
            date ?? Date, DayType.Working, AttendanceStatus.Present, null, null, 480, 0, 0,
            outcome.RawOtMinutes, outcome.PunchedOtMinutes, outcome.Multiplier, outcome.EquivalentMinutes, outcome.ExceedsDailyCap,
            null, false, false, null);
        return OvertimeRecord.Create(AttendanceDaily.Create(EmployeeId, null, day, Now, AttendanceDaily.SystemActor), outcome);
    }
}

/// <summary>Which rule applies (FR-5.1, FR-5.5): the department's, else the company default, by effective date.</summary>
public sealed class OvertimeRuleBookTests
{
    private const long Sewing = 10;
    private const long Cutting = 11;

    private static readonly OvertimeTerms Terms = OvertimeTestData.Working;

    [Fact]
    public void A_department_rule_wins_over_the_company_default()
    {
        var company = Rule(1, null, Terms, new(2026, 1, 1));
        var sewing = Rule(2, Sewing, Terms with { RequiresPreApproval = true }, new(2026, 1, 1));
        var book = new OvertimeRuleBook([company, sewing]);

        book.Find(DayType.Working, Sewing, new(2026, 6, 1)).Should().BeSameAs(sewing);
    }

    [Fact]
    public void A_department_without_its_own_rule_falls_back_to_the_company_default()
    {
        var company = Rule(1, null, Terms, new(2026, 1, 1));
        var sewing = Rule(2, Sewing, Terms, new(2026, 1, 1));
        var book = new OvertimeRuleBook([company, sewing]);

        book.Find(DayType.Working, Cutting, new(2026, 6, 1)).Should().BeSameAs(company);
        book.Find(DayType.WeeklyOff, Sewing, new(2026, 6, 1)).Should().BeNull("no rule for weekly offs at all: no OT");
    }

    [Fact]
    public void The_rule_in_force_on_the_date_applies()
    {
        var old = Rule(1, Sewing, Terms, new(2026, 1, 1), to: new(2026, 6, 30));
        var current = Rule(2, Sewing, Terms with { Multiplier = 1.75m }, new(2026, 7, 1));
        var company = Rule(3, null, Terms, new(2026, 1, 1));
        var book = new OvertimeRuleBook([old, current, company]);

        book.Find(DayType.Working, Sewing, new(2026, 6, 30)).Should().BeSameAs(old);
        book.Find(DayType.Working, Sewing, new(2026, 7, 1)).Should().BeSameAs(current);
        book.Find(DayType.Working, Sewing, new(2025, 12, 31)).Should().BeNull("nothing was in force before 2026");
    }

    [Fact]
    public void A_retired_department_rule_falls_back_to_the_company_default()
    {
        var company = Rule(1, null, Terms, new(2026, 1, 1));
        var sewing = Rule(2, Sewing, Terms, new(2026, 1, 1));
        sewing.Deactivate();

        new OvertimeRuleBook([company, sewing]).Find(DayType.Working, Sewing, new(2026, 6, 1)).Should().BeSameAs(company);
    }

    [Fact]
    public void A_record_keeps_the_rule_it_was_calculated_with_even_after_a_new_rule_takes_over_its_date()
    {
        var original = Rule(1, Sewing, Terms, new(2026, 1, 1));
        original.Deactivate();
        var replacement = Rule(2, Sewing, Terms with { Multiplier = 2.0m }, new(2026, 1, 1));
        var book = new OvertimeRuleBook([original, replacement]);

        book.Resolve(pinnedRuleId: 1, DayType.Working, Sewing, new(2026, 6, 1)).Should().BeSameAs(original);
        book.Resolve(pinnedRuleId: null, DayType.Working, Sewing, new(2026, 6, 1)).Should().BeSameAs(replacement);
    }

    [Fact]
    public void A_record_whose_day_type_changed_takes_the_rule_for_its_new_day_type()
    {
        var working = Rule(1, null, Terms, new(2026, 1, 1));
        var holiday = Rule(2, null, Terms with { Multiplier = 2.5m }, new(2026, 1, 1), dayType: DayType.Holiday);
        var book = new OvertimeRuleBook([working, holiday]);

        book.Resolve(pinnedRuleId: 1, DayType.Holiday, Sewing, new(2026, 6, 1)).Should().BeSameAs(holiday);
    }

    [Fact]
    public void A_rule_in_use_may_change_only_its_name_and_end_date()
    {
        var rule = Rule(1, Sewing, Terms, new(2026, 1, 1));

        rule.KeepsHistory(Sewing, DayType.Working, Terms, new(2026, 1, 1)).Should().BeTrue();
        rule.KeepsHistory(Sewing, DayType.Working, Terms with { RoundingMinutes = 1 }, new(2026, 1, 1)).Should().BeFalse();
        rule.KeepsHistory(Sewing, DayType.Working, Terms with { Multiplier = 2.0m }, new(2026, 1, 1)).Should().BeFalse();
        rule.KeepsHistory(Sewing, DayType.Working, Terms with { RequiresPreApproval = true }, new(2026, 1, 1)).Should().BeFalse();
        rule.KeepsHistory(Cutting, DayType.Working, Terms, new(2026, 1, 1)).Should().BeFalse();
        rule.KeepsHistory(Sewing, DayType.Working, Terms, new(2026, 2, 1)).Should().BeFalse();
    }

    [Theory]
    [InlineData(0, 30, 15, null, null, "multiplier")]
    [InlineData(100, 30, 15, null, null, "multiplier")]
    [InlineData(1.5, -1, 15, null, null, "minimum")]
    [InlineData(1.5, 30, 15, 0, null, "daily cap")]
    [InlineData(1.5, 30, 15, null, 0, "monthly cap")]
    public void Invalid_terms_are_refused(double multiplier, int minimum, int rounding, int? dailyCap, int? monthlyCap, string problem)
    {
        var terms = new OvertimeTerms((decimal)multiplier, minimum, rounding, OvertimeRoundingMode.Down, dailyCap, monthlyCap);

        OvertimeRule.FindProblem(DayType.Working, terms, new(2026, 1, 1), null).Should().Contain(problem);
        FluentActions.Invoking(() => OvertimeRule.Create("x", null, DayType.Working, terms, new(2026, 1, 1), null))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_rule_cant_end_before_it_starts()
    {
        OvertimeRule.FindProblem(DayType.Working, Terms, new(2026, 2, 1), new(2026, 1, 31)).Should().NotBeNull();
    }

    private static OvertimeRule Rule(
        long id, long? departmentId, OvertimeTerms terms, DateOnly from, DateOnly? to = null, DayType dayType = DayType.Working) =>
        OvertimeTestData.WithId(OvertimeRule.Create($"Rule {id}", departmentId, dayType, terms, from, to), id);
}

/// <summary>Pre-approval (FR-5.5): raised by a manager before the day, never for themselves (BR-09).</summary>
public sealed class OvertimeAuthorizationTests
{
    private static readonly DateOnly Today = new(2026, 11, 2);
    private static readonly DateTime Now = new(2026, 11, 2, 4, 0, 0, DateTimeKind.Utc);

    private static readonly Domain.Organization.Employee Worker = CaptureTestData.Employee(7);
    private static readonly Domain.Organization.Employee Manager = CaptureTestData.Employee(2, "Nusrat");

    [Fact]
    public void A_manager_authorizes_OT_before_the_day_and_the_date_is_recalculated()
    {
        var authorization = OvertimeAuthorization.Raise(Worker, Manager, Today.AddDays(1), 120, " Shipment ", Now, Today);

        authorization.Status.Should().Be(OvertimeAuthorizationStatus.Authorized);
        authorization.AuthorizedMinutes.Should().Be(120);
        authorization.Reason.Should().Be("Shipment");
        authorization.RequestedById.Should().Be(Manager.Id);
        authorization.DomainEvents.Should().ContainSingle().Which.Should().BeEquivalentTo(new AttendanceRecalculationRequested(
            [Worker.Id], Today.AddDays(1), Today.AddDays(1), RecalculationReason.OvertimeAuthorizationChanged));
    }

    [Fact]
    public void Nobody_authorizes_their_own_OT_BR09()
    {
        FluentActions.Invoking(() => OvertimeAuthorization.Raise(Manager, Manager, Today, 60, "Mine", Now, Today))
            .Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
    }

    [Fact]
    public void OT_is_never_authorized_after_the_day()
    {
        FluentActions.Invoking(() => OvertimeAuthorization.Raise(Worker, Manager, Today.AddDays(-1), 60, "Late", Now, Today))
            .Should().Throw<InvalidOperationException>();

        var authorization = OvertimeAuthorization.Raise(Worker, Manager, Today, 60, "Today", Now, Today);
        authorization.Invoking(a => a.Update(90, "Longer", Today.AddDays(1))).Should().Throw<InvalidOperationException>();
        authorization.Invoking(a => a.Cancel(Manager, Now, Today.AddDays(1))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Changing_the_minutes_or_cancelling_requests_a_recalculation()
    {
        var authorization = OvertimeAuthorization.Raise(Worker, Manager, Today, 60, "Shipment", Now, Today);
        authorization.ClearDomainEvents();

        authorization.Update(60, "Reworded", Today);
        authorization.DomainEvents.Should().BeEmpty("the minutes didn't change");

        authorization.Update(90, "Reworded", Today);
        authorization.Cancel(Manager, Now, Today);

        authorization.DomainEvents.Should().HaveCount(2);
        authorization.Status.Should().Be(OvertimeAuthorizationStatus.Cancelled);
        authorization.CancelledById.Should().Be(Manager.Id);
        authorization.Invoking(a => a.Cancel(Manager, Now, Today)).Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(OvertimeAuthorization.MaxMinutes + 1)]
    public void Authorized_minutes_are_from_one_minute_to_a_day(int minutes)
    {
        FluentActions.Invoking(() => OvertimeAuthorization.Raise(Worker, Manager, Today, minutes, "x", Now, Today))
            .Should().Throw<ArgumentOutOfRangeException>();
    }
}
