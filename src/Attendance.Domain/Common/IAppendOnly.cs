namespace Attendance.Domain.Common;

/// <summary>
/// An insert-only table: a saved row is never updated or deleted, not even soft-deleted. Raw punches are
/// the first (FR-3.4, BR-10); the audit log joins them later. The persistence layer refuses to save a
/// change to one, and the database refuses it too, whoever sends it.
/// </summary>
public interface IAppendOnly;
