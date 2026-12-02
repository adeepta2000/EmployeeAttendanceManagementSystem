using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using FluentAssertions;

namespace Attendance.Domain.Tests.Processing;

/// <summary>The stored daily row: it is written only when the calculation changes, which makes re-runs no-ops (FR-4.5).</summary>
public sealed class AttendanceDailyTests
{
    private static readonly DateOnly Date = new(2026, 11, 2);
    private static readonly DateTime FirstRun = new(2026, 11, 3, 1, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SecondRun = new(2026, 11, 4, 1, 0, 0, DateTimeKind.Utc);

    private static readonly AttendanceResult Present = new(
        Date, DayType.Working, AttendanceStatus.Present, new DateTime(2026, 11, 2, 9, 0, 0), new DateTime(2026, 11, 2, 18, 0, 0),
        WorkedMinutes: 480, LateInMinutes: 0, EarlyOutMinutes: 0, OtMinutes: 0, PunchedOtMinutes: 0, OtMultiplier: 1.5m, OtEquivalentMinutes: 0,
        OtExceedsDailyCap: false, Leave: null, IsRegularized: false, HasAnomaly: false, AnomalyNote: null);

    [Fact]
    public void Applying_the_same_result_again_changes_nothing()
    {
        var row = AttendanceDaily.Create(7, 3, Present, FirstRun, AttendanceDaily.SystemActor);

        row.Apply(3, Present, SecondRun, "someone-else").Should().BeFalse();

        row.ProcessedAtUtc.Should().Be(FirstRun);
        row.ProcessedBy.Should().Be(AttendanceDaily.SystemActor);
    }

    [Fact]
    public void Applying_a_different_result_overwrites_the_values_and_the_processing_stamp()
    {
        var row = AttendanceDaily.Create(7, 3, Present, FirstRun, AttendanceDaily.SystemActor);
        var late = Present with { LateInMinutes = 25 };

        row.Apply(3, late, SecondRun, "hr-user").Should().BeTrue();

        row.LateInMinutes.Should().Be(25);
        row.ProcessedAtUtc.Should().Be(SecondRun);
        row.ProcessedBy.Should().Be("hr-user");
    }

    [Fact]
    public void A_different_shift_alone_counts_as_a_change()
    {
        var row = AttendanceDaily.Create(7, 3, Present, FirstRun, AttendanceDaily.SystemActor);

        row.Apply(4, Present, SecondRun, AttendanceDaily.SystemActor).Should().BeTrue();
        row.ShiftId.Should().Be(4);
    }

    [Fact]
    public void A_removed_row_is_restored_by_the_next_calculation()
    {
        var row = AttendanceDaily.Create(7, 3, Present, FirstRun, AttendanceDaily.SystemActor);

        row.Remove().Should().BeTrue();
        row.Remove().Should().BeFalse();
        row.Apply(3, Present, SecondRun, AttendanceDaily.SystemActor).Should().BeTrue("restoring is a change even with equal values");

        row.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void A_result_for_another_date_is_refused()
    {
        var row = AttendanceDaily.Create(7, 3, Present, FirstRun, AttendanceDaily.SystemActor);

        row.Invoking(r => r.Apply(3, Present with { AttendanceDate = Date.AddDays(1) }, SecondRun, AttendanceDaily.SystemActor))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void The_processing_time_must_be_UTC()
    {
        var local = DateTime.SpecifyKind(FirstRun, DateTimeKind.Unspecified);

        FluentActions.Invoking(() => AttendanceDaily.Create(7, 3, Present, local, AttendanceDaily.SystemActor))
            .Should().Throw<ArgumentException>();
    }
}
