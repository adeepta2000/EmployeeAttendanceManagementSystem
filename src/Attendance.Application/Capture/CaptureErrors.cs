using Attendance.Domain.Capture;
using Attendance.Shared.Results;

namespace Attendance.Application.Capture;

public static class PunchErrors
{
    /// <summary>Also returned for a punch of an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error NotFound = new("punch.not_found", "The punch was not found.", ErrorType.NotFound);

    public static readonly Error NoEmployeeRecord = new(
        "punch.no_employee_record", "Your account isn't linked to an active employee record, so it can't punch.", ErrorType.Forbidden);

    public static readonly Error LocationRequired = new(
        "punch.location_required",
        "Your work location only accepts punches made on site. Allow location access and try again.",
        ErrorType.Validation);

    public static readonly Error OutsideGeofence = new(
        "punch.outside_geofence",
        "You're outside your work location's punch area. Punch on site, or raise a regularization request.",
        ErrorType.Validation);
}

public static class PunchImportErrors
{
    public static Error InvalidFile(string message) => new("punch_import.invalid_file", message, ErrorType.Validation);
}

public static class RegularizationErrors
{
    /// <summary>Also returned for a request of an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error NotFound = new(
        "regularization.not_found", "The regularization request was not found.", ErrorType.NotFound);

    public static readonly Error NoEmployeeRecord = new(
        "regularization.no_employee_record", "Your account isn't linked to an active employee record.", ErrorType.Forbidden);

    public static readonly Error BeforeJoining = new(
        "regularization.before_joining", "You hadn't joined yet on that date.", ErrorType.Validation);

    public static readonly Error NotRequester = new(
        "regularization.not_requester", "Only the employee who raised the request can change or cancel it.", ErrorType.Forbidden);

    /// <summary>BR-09: nobody decides their own request, whatever roles they hold.</summary>
    public static readonly Error SelfApproval = new(
        "regularization.self_approval", "You can't approve or reject your own regularization request.", ErrorType.Forbidden);

    public static Error InvalidTimes(string message) => new("regularization.invalid_times", message, ErrorType.Validation);

    public static Error NotPending(RegularizationStatus status) =>
        new("regularization.not_pending", $"The request is already {status.ToString().ToLowerInvariant()}.", ErrorType.Conflict);

    public static Error PendingExists(DateOnly date) => new(
        "regularization.pending_exists",
        $"There is already a pending request for {date:yyyy-MM-dd}. Change that one instead.",
        ErrorType.Conflict);
}
