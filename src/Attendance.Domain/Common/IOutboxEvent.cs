namespace Attendance.Domain.Common;

/// <summary>
/// A domain event delivered through the transactional outbox instead of in process: the persistence layer stores it
/// in the same transaction as the change that raised it, and a background reader handles it after the commit. So it
/// is never lost when the change commits, and never handled when the change rolls back (FR-11).
/// </summary>
/// <remarks>
/// It is serialized to JSON by its type name, so keep it a record of plain values (public keys, enums, dates), rename
/// it only with a data migration, and never carry an internal ID of a row that is being added: that ID doesn't exist
/// until the save.
/// </remarks>
public interface IOutboxEvent : IDomainEvent;
