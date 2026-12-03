using Attendance.Application.Common.Interfaces;
using Attendance.Application.Notifications.Outbox;
using Attendance.Domain.Common;
using Attendance.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Attendance.Infrastructure.Persistence.Interceptors;

/// <summary>
/// The writing half of the transactional outbox (FR-11): every <see cref="IOutboxEvent"/> raised by a tracked entity
/// becomes an <see cref="OutboxMessage"/> row in the same save, so the event commits exactly when the change does. A
/// leave approval is never committed without its notification, and a rolled-back approval leaves no message behind.
/// The unit of work doesn't dispatch these events in process.
/// </summary>
/// <remarks>
/// After a successful save it wakes the reader (<see cref="IOutboxSignal"/>). Inside an explicit transaction that
/// is before the commit; the reader only ever sees committed rows, and its schedule picks up anything it missed.
/// </remarks>
public sealed class OutboxInterceptor(IRequestContext request, TimeProvider timeProvider, IOutboxSignal signal) : SaveChangesInterceptor
{
    // Events already written by a save that succeeded or is in flight, so a second save of the same entities (one not
    // made through the unit of work, which clears them) writes nothing twice.
    private readonly HashSet<object> _written = new(ReferenceEqualityComparer.Instance);
    private readonly List<(IOutboxEvent Event, OutboxMessage Message)> _pending = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Write(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Write(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Saved();
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Saved();
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Forget(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Forget(eventData.Context);
        return Task.CompletedTask;
    }

    public override void SaveChangesCanceled(DbContextEventData eventData) => Forget(eventData.Context);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Forget(eventData.Context);
        return Task.CompletedTask;
    }

    private void Write(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var events = context.ChangeTracker.Entries<IHasDomainEvents>()
            .SelectMany(entry => entry.Entity.DomainEvents.OfType<IOutboxEvent>())
            .Where(e => !_written.Contains(e))
            .ToList();

        foreach (var outboxEvent in events)
        {
            var message = OutboxMessage.Create(
                OutboxSerializer.TypeName(outboxEvent),
                OutboxSerializer.Serialize(outboxEvent),
                now,
                request.CorrelationId);
            context.Add(message);
            _written.Add(outboxEvent);
            _pending.Add((outboxEvent, message));
        }
    }

    private void Saved()
    {
        if (_pending.Count > 0)
        {
            _pending.Clear();
            signal.MessagesWritten();
        }
    }

    // The save failed: take the messages back out and let a retry write them again with its own save.
    private void Forget(DbContext? context)
    {
        foreach (var (outboxEvent, message) in _pending)
        {
            _written.Remove(outboxEvent);
            if (context?.Entry(message) is { State: EntityState.Added } entry)
            {
                entry.State = EntityState.Detached;
            }
        }

        _pending.Clear();
    }
}

/// <summary>Wakes the outbox reader after a save wrote messages. Best effort: the reader also runs on a schedule.</summary>
public interface IOutboxSignal
{
    void MessagesWritten();
}
