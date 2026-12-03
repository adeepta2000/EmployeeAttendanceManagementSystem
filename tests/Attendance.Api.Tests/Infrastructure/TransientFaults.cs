using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Domain.Processing;
using Attendance.Infrastructure.Persistence;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>
/// Makes saves fail as a deadlock victim's would, so tests can prove that work is retried without having to win a
/// race against SQL Server's deadlock monitor. None fails until a test arms it; a test that arms it resets it.
/// </summary>
public sealed class TransientFaults
{
    private int _remaining;

    /// <summary>The next <paramref name="count"/> saves that write AttendanceDaily rows throw <see cref="TransientConflictException"/>.</summary>
    public void FailNextAttendanceSaves(int count) => Volatile.Write(ref _remaining, count);

    public int Remaining => Volatile.Read(ref _remaining);

    public void Reset() => Volatile.Write(ref _remaining, 0);

    internal bool TryTake()
    {
        while (true)
        {
            var remaining = Volatile.Read(ref _remaining);
            if (remaining <= 0)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _remaining, remaining - 1, remaining) == remaining)
            {
                return true;
            }
        }
    }
}

/// <summary>
/// Wraps the app's unit of work. An armed fault throws before anything is sent, which leaves the database exactly as
/// a deadlock's rollback would.
/// </summary>
internal sealed class FaultInjectingUnitOfWork(IUnitOfWork inner, AttendanceDbContext db, TransientFaults faults) : IUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (db.ChangeTracker.Entries<AttendanceDaily>().Any() && faults.TryTake())
        {
            throw new TransientConflictException(
                "Injected by the tests: the save was chosen as a deadlock victim.",
                new InvalidOperationException("Injected deadlock."));
        }

        return inner.SaveChangesAsync(cancellationToken);
    }

    public void DiscardChanges() => inner.DiscardChanges();
}
