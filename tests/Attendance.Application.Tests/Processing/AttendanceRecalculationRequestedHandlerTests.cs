using Attendance.Application.Processing;
using Attendance.Application.Processing.Abstractions;
using Attendance.Application.Tests.Persistence;
using Attendance.Domain.Processing;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Attendance.Application.Tests.Processing;

/// <summary>A change to an input of processing queues the affected dates for processing again (spec §2.7).</summary>
public sealed class AttendanceRecalculationRequestedHandlerTests
{
    // 2026-11-28 10:00 in Asia/Dhaka.
    private static readonly TestClock Clock = new(new DateTimeOffset(2026, 11, 28, 4, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly Today = new(2026, 11, 28);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Queues_the_changed_dates_for_the_changed_employees_as_the_system()
    {
        var queue = new RecordingQueue();

        await Handler(queue).HandleAsync(
            new AttendanceRecalculationRequested([7, 9], Today.AddDays(-3), Today.AddDays(-1), RecalculationReason.RegularizationApproved), Ct);

        var request = queue.Requests.Should().ContainSingle().Subject;
        request.FromDate.Should().Be(Today.AddDays(-3));
        request.ToDate.Should().Be(Today.AddDays(-1));
        request.EmployeeIds.Should().Equal(7, 9);
        request.ProcessedBy.Should().Be(AttendanceDaily.SystemActor);
        request.Reason.Should().Be("RegularizationApproved");
    }

    [Fact]
    public async Task Leaves_future_dates_to_the_nightly_run()
    {
        var queue = new RecordingQueue();

        await Handler(queue).HandleAsync(
            new AttendanceRecalculationRequested([7], Today.AddDays(-1), Today.AddDays(30), RecalculationReason.RosterChanged), Ct);
        await Handler(queue).HandleAsync(
            new AttendanceRecalculationRequested([7], Today.AddDays(1), Today.AddDays(30), RecalculationReason.RosterChanged), Ct);

        queue.Requests.Should().ContainSingle().Which.ToDate.Should().Be(Today);
    }

    [Fact]
    public async Task Splits_a_long_range_into_runs_a_command_accepts()
    {
        var queue = new RecordingQueue();

        await Handler(queue).HandleAsync(
            new AttendanceRecalculationRequested([7], new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), RecalculationReason.PunchesImported), Ct);

        queue.Requests.Select(r => (r.FromDate, r.ToDate)).Should().Equal(
            (new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 2)),
            (new DateOnly(2026, 4, 3), new DateOnly(2026, 6, 30)));
    }

    [Fact]
    public async Task A_failure_to_queue_never_fails_the_change_that_raised_the_event()
    {
        var handler = Handler(new FailingQueue());

        await handler.Invoking(h => h.HandleAsync(
                new AttendanceRecalculationRequested([7], Today, Today, RecalculationReason.RosterChanged), Ct))
            .Should().NotThrowAsync();
    }

    private static AttendanceRecalculationRequestedHandler Handler(IAttendanceProcessingQueue queue) =>
        new(queue, Clock, NullLogger<AttendanceRecalculationRequestedHandler>.Instance);

    private sealed class RecordingQueue : IAttendanceProcessingQueue
    {
        public List<AttendanceProcessingRequest> Requests { get; } = [];

        public string Enqueue(AttendanceProcessingRequest request)
        {
            Requests.Add(request);
            return Requests.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private sealed class FailingQueue : IAttendanceProcessingQueue
    {
        public string Enqueue(AttendanceProcessingRequest request) => throw new InvalidOperationException("Storage is down.");
    }
}
