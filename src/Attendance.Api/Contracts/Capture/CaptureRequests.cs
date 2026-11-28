using Attendance.Application.Capture.Punches;
using Attendance.Application.Capture.Regularizations;
using Attendance.Domain.Capture;

namespace Attendance.Api.Contracts.Capture;

// Request bodies are separate from the commands: the server sets the punch time and the client address,
// and the PublicId of a request comes from the route. Binding the commands directly would let a body set them.

/// <summary>A punch in or out. There is deliberately no time field: the server's clock is the punch time (FR-3.1).</summary>
/// <param name="Source">Web or Mobile.</param>
/// <param name="Latitude">Where the punch is made, in decimal degrees; required at a work location with a geofence (FR-3.2).</param>
public sealed record PunchRequest(PunchType PunchType, PunchSource Source, decimal? Latitude, decimal? Longitude)
{
    public RecordPunchCommand ToCommand(string ipAddress) => new(PunchType, Source, Latitude, Longitude, ipAddress);
}

/// <param name="FromDate">First Asia/Dhaka date, inclusive.</param>
/// <param name="ToDate">Last date, inclusive; at most 92 days after the first.</param>
/// <param name="EmployeeId">PublicId of one employee in your scope.</param>
public sealed record PunchListRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? EmployeeId,
    int Page = 1,
    int PageSize = ListPunchesQuery.DefaultPageSize)
{
    public ListPunchesQuery ToQuery() => new(FromDate, ToDate, EmployeeId, Page, PageSize);
}

/// <param name="RequestedInLocal">Asia/Dhaka wall-clock time without an offset, e.g. "2026-11-27T09:00:00"; omit to leave the in punch alone.</param>
/// <param name="RequestedOutLocal">The same for the out time; on the next day for a night shift.</param>
public sealed record RaiseRegularizationRequest(
    DateOnly AttendanceDate,
    DateTime? RequestedInLocal,
    DateTime? RequestedOutLocal,
    string Reason)
{
    public RaiseRegularizationCommand ToCommand() => new(AttendanceDate, RequestedInLocal, RequestedOutLocal, Reason);
}

/// <inheritdoc cref="RaiseRegularizationRequest" />
public sealed record UpdateRegularizationRequest(DateTime? RequestedInLocal, DateTime? RequestedOutLocal, string Reason)
{
    public UpdateRegularizationCommand ToCommand(Guid publicId) => new(publicId, RequestedInLocal, RequestedOutLocal, Reason);
}

/// <param name="Comment">Optional when approving; required when rejecting.</param>
public sealed record RegularizationDecisionRequest(string? Comment);

/// <param name="EmployeeId">PublicId of one employee in your scope.</param>
/// <param name="Status">Pending for the approvals inbox.</param>
public sealed record RegularizationListRequest(
    Guid? EmployeeId,
    RegularizationStatus? Status,
    DateOnly? FromDate,
    DateOnly? ToDate,
    int Page = 1,
    int PageSize = ListRegularizationsQuery.DefaultPageSize)
{
    public ListRegularizationsQuery ToQuery() => new(EmployeeId, Status, FromDate, ToDate, Page, PageSize);
}
