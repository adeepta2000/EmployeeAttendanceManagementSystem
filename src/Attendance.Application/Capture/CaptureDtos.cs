using Attendance.Application.Organization;
using Attendance.Domain.Capture;

namespace Attendance.Application.Capture;

/// <summary>
/// A raw punch. Its coordinates and IP address are recorded but not returned: no screen needs them, and
/// both are personal data.
/// </summary>
/// <param name="PunchTimeLocal">Asia/Dhaka wall-clock time.</param>
/// <param name="IsWithinGeofence">True when checked against the work location's geofence; null when there was none.</param>
public sealed record PunchDto(
    Guid PublicId,
    EmployeeRef Employee,
    DateTime PunchTimeUtc,
    DateTime PunchTimeLocal,
    PunchType PunchType,
    PunchSource Source,
    string? DeviceId,
    bool? IsWithinGeofence);

/// <param name="RequestedInLocal">Asia/Dhaka wall-clock time, whole minutes.</param>
/// <param name="ApprovedAtUtc">When it was approved or rejected.</param>
/// <param name="CreatedAt">When it was raised (UTC).</param>
public sealed record RegularizationDto(
    Guid PublicId,
    EmployeeRef Employee,
    DateOnly AttendanceDate,
    DateTime? RequestedInLocal,
    DateTime? RequestedOutLocal,
    string Reason,
    RegularizationStatus Status,
    EmployeeRef? Approver,
    DateTime? ApprovedAtUtc,
    string? ApproverComment,
    bool AppliedToAttendance,
    DateTime CreatedAt);

/// <param name="TotalRows">Data rows in the file.</param>
/// <param name="Imported">Punches stored by this import.</param>
/// <param name="Duplicates">Rows stored by an earlier import, or repeated in the file: skipped, not errors.</param>
/// <param name="Failed">Rows refused; each has at least one entry in <see cref="Errors"/>.</param>
public sealed record PunchImportResult(
    int TotalRows,
    int Imported,
    int Duplicates,
    int Failed,
    IReadOnlyList<PunchImportError> Errors);

/// <param name="RowNumber">The line in a CSV file (the header is line 1), or the 1-based position in a JSON array.</param>
/// <param name="Column">The field at fault, or null for the row as a whole.</param>
public sealed record PunchImportError(int RowNumber, string? EmployeeCode, string? Column, string Message);
