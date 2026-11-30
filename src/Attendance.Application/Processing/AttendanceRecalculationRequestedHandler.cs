using Attendance.Application.Common.Events;
using Attendance.Application.Processing.Abstractions;
using Attendance.Application.Scheduling;
using Attendance.Domain.Common;
using Attendance.Domain.Processing;
using Microsoft.Extensions.Logging;

namespace Attendance.Application.Processing;

/// <summary>
/// Processes the affected dates again when an input of attendance processing changes (FR-2.5, spec §2.7): a
/// roster change, an approved regularization, a punch import, or leave approved or cancelled (FR-6.6, FR-6.7).
/// So a change anywhere converges to the same result as processing from scratch.
/// </summary>
/// <remarks>
/// It queues background jobs rather than processing inline: one bulk roster assignment can cover tens of
/// thousands of employee-days. Dates after today are left to the nightly run, which reaches them in turn.
/// A range longer than a run allows is split. Not yet: skipping locked periods (Phase 6, FR-10.1).
/// </remarks>
internal sealed class AttendanceRecalculationRequestedHandler(
    IAttendanceProcessingQueue queue,
    TimeProvider timeProvider,
    ILogger<AttendanceRecalculationRequestedHandler> logger)
    : IDomainEventHandler<AttendanceRecalculationRequested>
{
    public Task HandleAsync(AttendanceRecalculationRequested domainEvent, CancellationToken cancellationToken)
    {
        var today = BusinessTime.Today(timeProvider.GetUtcNow().UtcDateTime);
        var to = domainEvent.To < today ? domainEvent.To : today;
        if (domainEvent.EmployeeIds.Count == 0 || domainEvent.From > to)
        {
            return Task.CompletedTask;
        }

        // The change is already saved, so failing to queue must not fail the request that made it.
        try
        {
            for (var from = domainEvent.From; from <= to; from = from.AddDays(ScheduleLimits.MaxRangeDays))
            {
                var chunkEnd = from.AddDays(ScheduleLimits.MaxRangeDays - 1);
                queue.Enqueue(new AttendanceProcessingRequest(
                    from,
                    chunkEnd < to ? chunkEnd : to,
                    domainEvent.EmployeeIds,
                    AttendanceDaily.SystemActor,
                    domainEvent.Reason.ToString()));
            }
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Could not queue the attendance recalculation ({Reason}) for {EmployeeCount} employees from {From} to {To}; process those dates by hand",
                domainEvent.Reason, domainEvent.EmployeeIds.Count, domainEvent.From, to);
        }

        return Task.CompletedTask;
    }
}
