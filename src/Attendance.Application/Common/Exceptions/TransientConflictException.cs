namespace Attendance.Application.Common.Exceptions;

/// <summary>
/// A save that the database stopped because it collided with a concurrent request (a deadlock): it rolled back
/// the whole transaction, so nothing was written and the same work can be run again. A query that deadlocks throws the
/// provider's exception instead; <see cref="Interfaces.IDeadlockDetector"/> recognizes both.
/// </summary>
public sealed class TransientConflictException(string message, Exception innerException)
    : Exception(message, innerException);
