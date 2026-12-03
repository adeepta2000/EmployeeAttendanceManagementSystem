using Attendance.Domain.Common;
using Attendance.Domain.Leave;
using Attendance.Domain.Notifications;
using Attendance.Domain.Processing;
using Attendance.Domain.Tests.Capture;
using FluentAssertions;

namespace Attendance.Domain.Tests.Leave;

/// <summary>
/// The leave workflow (FR-6.5 to FR-6.7), the balance moves of BR-13 and BR-09's separation of duties.
/// </summary>
public sealed class LeaveApplicationTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Tue1 = new(2026, 12, 1);
    private static readonly DateOnly Thu3 = new(2026, 12, 3);

    private readonly Domain.Organization.Employee _applicant = CaptureTestData.Employee(1);
    private readonly Domain.Organization.Employee _manager = CaptureTestData.Employee(2, "Nusrat");
    private readonly Domain.Organization.Employee _hr = CaptureTestData.Employee(3, "Farhana");

    [Fact]
    public void Submitting_records_one_day_row_per_working_day_and_waits_for_the_manager()
    {
        var application = Submit(LeaveType());

        application.Status.Should().Be(LeaveApplicationStatus.Pending);
        application.AwaitingLevel.Should().Be(LeaveApprovalLevel.Manager);
        application.TotalDays.Should().Be(3);
        application.Days.Select(d => (d.LeaveDate, d.EmployeeId)).Should().Equal((Tue1, 1L), (Tue1.AddDays(1), 1L), (Thu3, 1L));
        application.HoldsReservation.Should().BeTrue();
        application.DomainEvents.Should().ContainSingle("FR-11.2: the approver hears of it")
            .Which.Should().Be(new LeaveApplicationSubmitted(application.PublicId));
    }

    [Fact]
    public void Without_HR_the_managers_approval_is_final_and_recalculates_the_dates()
    {
        var application = Submit(LeaveType());

        application.Approve(_manager, Now, "Enjoy").Should().BeTrue();

        application.Status.Should().Be(LeaveApplicationStatus.Approved);
        application.AwaitingLevel.Should().BeNull();
        application.Approvals.Should().ContainSingle().Which.Should().Match<LeaveApproval>(a =>
            a.ApprovalLevel == LeaveApprovalLevel.Manager && a.ApproverId == 2 && a.Status == LeaveApprovalDecision.Approved && a.Comment == "Enjoy");
        application.DomainEvents.OfType<AttendanceRecalculationRequested>().Should().ContainSingle().Which.Should().BeEquivalentTo(
            new AttendanceRecalculationRequested([1L], Tue1, Thu3, RecalculationReason.LeaveApproved));
        application.DomainEvents.OfType<LeaveApplicationDecided>().Should().Equal(
            new LeaveApplicationDecided(application.PublicId, LeaveApplicationStatus.Approved));
    }

    [Fact]
    public void With_HR_the_manager_approves_first_and_HR_makes_it_final()
    {
        var application = Submit(LeaveType(requiresHr: true));

        application.Approve(_manager, Now, null).Should().BeFalse();
        application.Status.Should().Be(LeaveApplicationStatus.ManagerApproved);
        application.AwaitingLevel.Should().Be(LeaveApprovalLevel.Hr);
        application.HoldsReservation.Should().BeTrue();
        application.DomainEvents.OfType<AttendanceRecalculationRequested>().Should().BeEmpty();
        application.DomainEvents.OfType<LeaveApplicationDecided>().Should().Equal(
            new LeaveApplicationDecided(application.PublicId, LeaveApplicationStatus.ManagerApproved));
        application.ClearDomainEvents();

        application.Approve(_hr, Now.AddHours(1), null).Should().BeTrue();
        application.Status.Should().Be(LeaveApplicationStatus.Approved);
        application.Approvals.Select(a => (a.ApprovalLevel, a.ApproverId)).Should().Equal((LeaveApprovalLevel.Manager, 2L), (LeaveApprovalLevel.Hr, 3L));
        application.DomainEvents.OfType<AttendanceRecalculationRequested>().Should().ContainSingle();
        application.DomainEvents.OfType<LeaveApplicationDecided>().Should().ContainSingle().Which.Status.Should().Be(LeaveApplicationStatus.Approved);
    }

    [Fact]
    public void An_employee_cant_decide_their_own_application_at_any_level_BR_09()
    {
        var application = Submit(LeaveType(requiresHr: true));

        application.Invoking(a => a.Approve(_applicant, Now, null)).Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
        application.Invoking(a => a.Reject(_applicant, Now, "No")).Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");

        application.Approve(_manager, Now, null);
        application.Invoking(a => a.Approve(_applicant, Now, null)).Should().Throw<InvalidOperationException>().WithMessage("*BR-09*");
        application.Status.Should().Be(LeaveApplicationStatus.ManagerApproved);
    }

    [Fact]
    public void The_HR_approval_comes_from_someone_other_than_the_approving_manager()
    {
        var application = Submit(LeaveType(requiresHr: true));
        application.Approve(_manager, Now, null);

        application.Invoking(a => a.Approve(_manager, Now, null)).Should().Throw<InvalidOperationException>().WithMessage("*someone other*");
    }

    [Fact]
    public void Rejecting_needs_a_reason_and_releases_the_days()
    {
        var application = Submit(LeaveType());

        application.Invoking(a => a.Reject(_manager, Now, " ")).Should().Throw<ArgumentException>();
        application.Reject(_manager, Now, "Peak season");

        application.Status.Should().Be(LeaveApplicationStatus.Rejected);
        application.Days.Should().OnlyContain(d => d.IsDeleted);
        application.Invoking(a => a.Approve(_manager, Now, null)).Should().Throw<InvalidOperationException>();
        application.Invoking(a => a.Cancel(Now, null)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Cancelling_pending_leave_releases_the_days_without_recalculating()
    {
        var application = Submit(LeaveType());

        application.Cancel(Now, null).Should().Be(LeaveApplicationStatus.Pending);

        application.Status.Should().Be(LeaveApplicationStatus.Cancelled);
        application.CancelledAtUtc.Should().Be(Now);
        application.Days.Should().OnlyContain(d => d.IsDeleted);
        application.DomainEvents.OfType<AttendanceRecalculationRequested>().Should().BeEmpty("pending leave isn't on attendance yet");
    }

    [Fact]
    public void Cancelling_approved_leave_recalculates_its_dates_FR_6_7()
    {
        var application = Submit(LeaveType());
        application.Approve(_manager, Now, null);
        application.ClearDomainEvents();

        application.Cancel(Now.AddDays(1), " Plans changed ").Should().Be(LeaveApplicationStatus.Approved);

        application.CancelReason.Should().Be("Plans changed");
        application.DomainEvents.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new AttendanceRecalculationRequested([1L], Tue1, Thu3, RecalculationReason.LeaveCancelled));
    }

    [Fact]
    public void The_policy_path_is_fixed_at_submission()
    {
        var type = LeaveType(requiresHr: false);
        var application = Submit(type);
        type.RequiresHrApproval = true;

        application.Approve(_manager, Now, null).Should().BeTrue();
    }

    [Fact]
    public void An_application_with_no_working_day_is_refused()
    {
        var count = LeaveDayCounter.Count(new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 5), false, false, LeaveDayCounterTests.Calendar);

        var act = () => LeaveApplication.Submit(_applicant, LeaveType(), count, false, false, "Rest", null, Now);

        act.Should().Throw<ArgumentException>();
    }

    private LeaveApplication Submit(LeaveType type) =>
        LeaveApplication.Submit(
            _applicant,
            type,
            LeaveDayCounter.Count(Tue1, Thu3, false, false, LeaveDayCounterTests.Calendar),
            isHalfDayStart: false,
            isHalfDayEnd: false,
            reason: "Family wedding",
            attachmentPath: null,
            appliedAtUtc: Now);

    internal static LeaveType LeaveType(bool requiresHr = false, bool isPaid = true)
    {
        var type = new LeaveType { Code = "CL", Name = "Casual Leave", AnnualEntitlementDays = 10, RequiresHrApproval = requiresHr, IsPaid = isPaid };
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(type, 7L);
        return type;
    }
}
