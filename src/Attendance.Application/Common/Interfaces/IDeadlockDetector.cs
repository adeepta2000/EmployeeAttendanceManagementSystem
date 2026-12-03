namespace Attendance.Application.Common.Interfaces;

/// <summary>
/// Recognizes a deadlock: the database stopped this work because it collided with a concurrent request, and rolled
/// back its whole transaction, so the same work can simply be run again.
/// </summary>
/// <remarks>
/// A save that deadlocks throws <see cref="Exceptions.TransientConflictException"/>. A query that deadlocks throws the
/// provider's own exception, because EF reports it while reading rows, where nothing can translate it; this tells
/// either kind apart from other failures without Application code knowing the provider.
/// </remarks>
public interface IDeadlockDetector
{
    bool IsDeadlock(Exception exception);
}
