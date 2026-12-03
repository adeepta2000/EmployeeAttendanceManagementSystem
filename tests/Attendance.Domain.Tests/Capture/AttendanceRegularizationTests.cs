using Attendance.Domain.Capture;
using Attendance.Domain.Notifications;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;
using FluentAssertions;

namespace Attendance.Domain.Tests.Capture;

/// <summary>
/// Regularization requests (FR-3.5): the times they may ask for, their workflow, separation of duties
/// (BR-09), and that approval asks for the date to be processed again over the raw punches (BR-10).
/// </summary>
public sealed class AttendanceRegularizationTests
{
    private static readonly Employee Rafiq = CaptureTestData.Employee(7);
    private static readonly Employee Nusrat = CaptureTestData.Employee(3, "Nusrat");

    private static readonly DateOnly Date = new(2026, 11, 26);
    private static readonly DateTime Now = new(2026, 11, 27, 10, 0, 0);
    private static readonly DateTime NowUtc = new(2026, 11, 27, 4, 0, 0, DateTimeKind.Utc);

    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 11, day, hour, minute, 0);

    [Fact]
    public void A_request_starts_pending_with_whole_minute_times_and_a_trimmed_reason()
    {
        var request = AttendanceRegularization.Raise(
            Rafiq, Date, new DateTime(2026, 11, 26, 9, 2, 45), At(26, 18), "  Forgot to punch in  ", Now);

        request.Status.Should().Be(RegularizationStatus.Pending);
        request.EmployeeId.Should().Be(7);
        request.AttendanceDate.Should().Be(Date);
        request.RequestedInLocal.Should().Be(At(26, 9, 2));
        request.RequestedOutLocal.Should().Be(At(26, 18));
        request.Reason.Should().Be("Forgot to punch in");
        request.ApproverId.Should().BeNull();
        request.AppliedToAttendance.Should().BeFalse();
        request.DomainEvents.Should().ContainSingle("FR-11.2: the approvers hear of it, nothing is recalculated")
            .Which.Should().Be(new RegularizationRaised(request.PublicId));
    }

    [Theory]
    [InlineData(null, null, "Give the in time")]
    [InlineData("2026-11-25T22:00", null, "in time must be on the attendance date")]
    [InlineData("2026-11-27T00:00", null, "in time must be on the attendance date")]
    [InlineData(null, "2026-11-28T01:00", "out time must be on the attendance date or")]
    [InlineData(null, "2026-11-26T00:00", "out time must be on the attendance date or")]
    [InlineData("2026-11-26T18:00", "2026-11-26T09:00", "after the in time")]
    [InlineData("2026-11-26T18:00", "2026-11-26T18:00", "after the in time")]
    [InlineData("2026-11-26T08:00", "2026-11-27T09:00", "at most 24 hours")]
    public void Times_that_dont_fit_the_date_are_refused(string? requestedIn, string? requestedOut, string problem)
    {
        RegularizationTimes.FindProblem(Date, Parse(requestedIn), Parse(requestedOut), Now)
            .Should().Contain(problem);
    }

    [Theory]
    [InlineData("2026-11-26T09:00", null)]
    [InlineData(null, "2026-11-26T18:00")]
    [InlineData("2026-11-26T09:00", "2026-11-26T18:00")]
    [InlineData("2026-11-26T22:00", "2026-11-27T06:00")] // night shift (BR-12): out on the next day
    [InlineData(null, "2026-11-27T06:00")]
    public void Times_on_the_date_or_a_night_shift_into_the_next_day_are_accepted(string? requestedIn, string? requestedOut)
    {
        RegularizationTimes.FindProblem(Date, Parse(requestedIn), Parse(requestedOut), Now).Should().BeNull();
    }

    [Fact]
    public void A_punch_that_hasnt_happened_yet_cant_be_corrected()
    {
        RegularizationTimes.FindProblem(new DateOnly(2026, 11, 27), At(27, 9), At(27, 18), Now)
            .Should().Contain("future");
        RegularizationTimes.FindProblem(new DateOnly(2026, 11, 27), At(27, 9), null, Now).Should().BeNull();
    }

    [Fact]
    public void Times_with_a_time_zone_are_refused()
    {
        var utc = new DateTime(2026, 11, 26, 3, 0, 0, DateTimeKind.Utc);

        RegularizationTimes.FindProblem(Date, utc, null, Now).Should().Contain("without a time zone");
    }

    [Fact]
    public void Approval_records_the_approver_and_asks_for_the_date_to_be_processed_again()
    {
        var request = Raise();
        request.ClearDomainEvents();

        request.Approve(Nusrat, NowUtc, "  Seen on CCTV  ");

        request.Status.Should().Be(RegularizationStatus.Approved);
        request.ApproverId.Should().Be(3);
        request.Approver.Should().BeSameAs(Nusrat);
        request.ApprovedAtUtc.Should().Be(NowUtc);
        request.ApproverComment.Should().Be("Seen on CCTV");
        request.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<AttendanceRecalculationRequested>()
            .Which.Should().Match<AttendanceRecalculationRequested>(e =>
                e.EmployeeIds.SequenceEqual(new long[] { 7 }) && e.From == Date && e.To == Date
                && e.Reason == RecalculationReason.RegularizationApproved);
    }

    [Fact]
    public void Rejection_says_why_and_changes_nothing_else()
    {
        var request = Raise();
        request.ClearDomainEvents();
        var withoutComment = () => request.Reject(Nusrat, NowUtc, " ");

        withoutComment.Should().Throw<ArgumentException>();
        request.Status.Should().Be(RegularizationStatus.Pending);

        request.Reject(Nusrat, NowUtc, "No gate record");
        request.Status.Should().Be(RegularizationStatus.Rejected);
        request.ApproverComment.Should().Be("No gate record");
        request.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Nobody_decides_their_own_request_BR_09()
    {
        var request = Raise();
        var approveOwn = () => request.Approve(Rafiq, NowUtc, null);
        var rejectOwn = () => request.Reject(Rafiq, NowUtc, "Changed my mind");

        approveOwn.Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
        rejectOwn.Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
        request.IsRequestedBy(7).Should().BeTrue();
        request.IsRequestedBy(3).Should().BeFalse();
        request.Status.Should().Be(RegularizationStatus.Pending);
    }

    [Fact]
    public void Only_a_pending_request_can_be_changed_cancelled_or_decided()
    {
        var approved = Raise();
        approved.Approve(Nusrat, NowUtc, null);

        var cancelled = Raise();
        cancelled.Cancel();
        cancelled.Status.Should().Be(RegularizationStatus.Cancelled);

        foreach (var request in new[] { approved, cancelled })
        {
            var update = () => request.Update(At(26, 9), null, "Again", Now);
            var cancel = () => request.Cancel();
            var approve = () => request.Approve(Nusrat, NowUtc, null);
            var reject = () => request.Reject(Nusrat, NowUtc, "No");

            update.Should().Throw<InvalidOperationException>();
            cancel.Should().Throw<InvalidOperationException>();
            approve.Should().Throw<InvalidOperationException>();
            reject.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public void The_requester_can_change_a_pending_request()
    {
        var request = Raise();

        request.Update(null, At(27, 6), "Night shift, out punch missing", Now);

        request.RequestedInLocal.Should().BeNull();
        request.RequestedOutLocal.Should().Be(At(27, 6));
        request.Reason.Should().Be("Night shift, out punch missing");
    }

    [Fact]
    public void An_invalid_change_is_refused_and_leaves_the_request_as_it_was()
    {
        var request = Raise();
        var update = () => request.Update(At(26, 18), At(26, 9), "Swapped", Now);

        update.Should().Throw<ArgumentException>();
        request.RequestedInLocal.Should().Be(At(26, 9));
        request.Reason.Should().Be("Forgot to punch in");
    }

    private static AttendanceRegularization Raise() =>
        AttendanceRegularization.Raise(Rafiq, Date, At(26, 9), null, "Forgot to punch in", Now);

    private static DateTime? Parse(string? value) => value is null ? null : DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Processing_marks_an_approved_request_applied_once()
    {
        var request = AttendanceRegularization.Raise(Rafiq, Date, At(26, 9), null, "Forgot to punch in", Now);
        request.Approve(Nusrat, NowUtc, comment: null);

        request.MarkApplied().Should().BeTrue();
        request.MarkApplied().Should().BeFalse("it was already applied");
        request.AppliedToAttendance.Should().BeTrue();
    }

    [Fact]
    public void Only_an_approved_request_is_applied_to_attendance()
    {
        var request = AttendanceRegularization.Raise(Rafiq, Date, At(26, 9), null, "Forgot to punch in", Now);

        request.Invoking(r => r.MarkApplied()).Should().Throw<InvalidOperationException>();
    }
}
