using Attendance.Domain.Leave;
using FluentAssertions;

namespace Attendance.Domain.Tests.Leave;

/// <summary>The submit checks that depend on the leave type and the dates (FR-6.1, FR-6.4).</summary>
public sealed class LeavePolicyTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static readonly DateOnly Tue1 = new(2026, 12, 1);
    private static readonly DateOnly Thu3 = new(2026, 12, 3);

    [Fact]
    public void A_plain_application_has_no_problem()
    {
        Problems(Casual(), Tue1, Thu3).Should().BeEmpty();
    }

    [Fact]
    public void Half_days_are_refused_where_the_leave_type_doesnt_allow_them()
    {
        Problems(Casual() with { AllowHalfDay = false }, Tue1, Thu3, halfDayStart: true)
            .Should().ContainSingle().Which.Code.Should().Be(LeavePolicy.Codes.HalfDayNotAllowed);
    }

    [Fact]
    public void A_half_day_on_a_weekly_off_is_refused()
    {
        var friday = new DateOnly(2026, 12, 4);
        Problems(Casual(), friday, friday.AddDays(2), halfDayStart: true)
            .Should().ContainSingle().Which.Code.Should().Be(LeavePolicy.Codes.HalfDayOnDayOff);
    }

    [Fact]
    public void A_range_entirely_on_weekly_offs_or_holidays_is_refused()
    {
        Problems(Casual(), new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 5))
            .Should().ContainSingle().Which.Code.Should().Be(LeavePolicy.Codes.NoWorkingDays);
    }

    [Fact]
    public void The_size_of_one_application_is_kept_within_the_types_limits()
    {
        var type = Casual() with { MinDaysPerApplication = 1, MaxDaysPerApplication = 2 };

        Problems(type, Tue1, Tue1, halfDayStart: true).Single().Code.Should().Be(LeavePolicy.Codes.BelowMinimum);
        Problems(type, Tue1, Thu3).Single().Code.Should().Be(LeavePolicy.Codes.AboveMaximum);
        Problems(type, Tue1, Tue1.AddDays(1)).Should().BeEmpty();
    }

    [Fact]
    public void Notice_is_counted_in_calendar_days_from_today()
    {
        var type = Casual() with { NoticeDays = 3 };

        Problems(type, Today.AddDays(2), Today.AddDays(2)).Single().Should().Match<LeaveProblem>(p =>
            p.Code == LeavePolicy.Codes.NoticeRequired && p.Message.Contains("3 Dec 2026"));
        Problems(type, Today.AddDays(3), Today.AddDays(3)).Should().BeEmpty();
    }

    [Fact]
    public void Without_notice_leave_may_be_applied_for_afterwards()
    {
        Problems(Casual() with { NoticeDays = 0 }, Today.AddDays(-6), Today.AddDays(-6)).Should().BeEmpty();
    }

    [Fact]
    public void An_attachment_is_required_above_the_threshold_only()
    {
        var sick = Casual() with { RequiresAttachment = true, AttachmentRequiredAfterDays = 2 };

        Problems(sick, Tue1, Tue1.AddDays(1), hasAttachment: false).Should().BeEmpty("two days is not over two");
        Problems(sick, Tue1, Thu3, hasAttachment: false).Single().Code.Should().Be(LeavePolicy.Codes.AttachmentRequired);
        Problems(sick, Tue1, Thu3, hasAttachment: true).Should().BeEmpty();
        Problems(sick, Tue1, Thu3, hasAttachment: null).Should().BeEmpty("a preview doesn't know about the file yet");
        Problems(sick with { AttachmentRequiredAfterDays = null }, Tue1, Tue1, hasAttachment: false)
            .Single().Code.Should().Be(LeavePolicy.Codes.AttachmentRequired);
    }

    private static IReadOnlyList<LeaveProblem> Problems(
        LeaveTypeTerms terms, DateOnly from, DateOnly to, bool halfDayStart = false, bool halfDayEnd = false, bool? hasAttachment = false)
    {
        var count = LeaveDayCounter.Count(from, to, halfDayStart, halfDayEnd, LeaveDayCounterTests.Calendar);
        return LeavePolicy.FindProblems(terms.ToLeaveType(), count, halfDayStart, halfDayEnd, Today, hasAttachment);
    }

    private static LeaveTypeTerms Casual() => new();

    /// <summary>A leave type's policy as a value, so each test changes one field with <c>with</c>.</summary>
    private sealed record LeaveTypeTerms
    {
        public bool AllowHalfDay { get; init; } = true;

        public decimal? MinDaysPerApplication { get; init; }

        public decimal? MaxDaysPerApplication { get; init; }

        public int NoticeDays { get; init; }

        public bool RequiresAttachment { get; init; }

        public int? AttachmentRequiredAfterDays { get; init; }

        public LeaveType ToLeaveType() => new()
        {
            Code = "CL",
            Name = "Casual Leave",
            AnnualEntitlementDays = 10,
            AllowHalfDay = AllowHalfDay,
            MinDaysPerApplication = MinDaysPerApplication,
            MaxDaysPerApplication = MaxDaysPerApplication,
            NoticeDays = NoticeDays,
            RequiresAttachment = RequiresAttachment,
            AttachmentRequiredAfterDays = AttachmentRequiredAfterDays,
        };
    }
}
