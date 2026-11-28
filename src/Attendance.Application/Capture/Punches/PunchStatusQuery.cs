using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Organization;
using Attendance.Application.Scheduling;
using Attendance.Application.Scheduling.Abstractions;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Results;

namespace Attendance.Application.Capture.Punches;

/// <summary>
/// What the punch screen (screen 6, spec §4.4) needs for the caller: the server's clock, today's shift, the work
/// location and its geofence, and whether they are punched in right now. Whether the one button says
/// "Punch in" or "Punch out" comes from here, never from the browser's memory.
/// </summary>
public sealed record GetMyPunchStatusQuery : IQuery<Result<MyPunchStatusDto>>
{
    /// <summary>
    /// An in punch older than this no longer holds the button at "Punch out": it is a forgotten out punch,
    /// which a regularization fixes, and the next punch is an in. Longer than any shift with its overtime.
    /// </summary>
    public static readonly TimeSpan OpenPunchLookback = TimeSpan.FromHours(20);
}

/// <param name="ServerTimeUtc">The server's clock: the screen shows this time, not the device's.</param>
/// <param name="Today">Today's Asia/Dhaka date.</param>
/// <param name="Shift">Today's effective shift; null if none is assigned.</param>
/// <param name="OpenPunch">The in punch the caller is punched in with; null when punched out.</param>
/// <param name="LastPunch">The latest punch in the lookback, in or out.</param>
public sealed record MyPunchStatusDto(
    EmployeeRef Employee,
    DateTime ServerTimeUtc,
    DateOnly Today,
    DayType DayType,
    string? HolidayName,
    ShiftDto? Shift,
    PunchLocationDto WorkLocation,
    PunchDto? OpenPunch,
    PunchDto? LastPunch);

/// <param name="Geofence">Where punches are accepted (FR-3.2); null when the location has none. Not personal data: it is the workplace.</param>
public sealed record PunchLocationDto(string Code, string Name, GeofenceDto? Geofence);

public sealed record GeofenceDto(decimal Latitude, decimal Longitude, int RadiusMeters);

internal sealed class GetMyPunchStatusQueryHandler(
    IPunchLogRepository punches,
    ICalendarRepository calendars,
    IUserContextService userContext,
    TimeProvider timeProvider)
    : IQueryHandler<GetMyPunchStatusQuery, Result<MyPunchStatusDto>>
{
    public async Task<Result<MyPunchStatusDto>> HandleAsync(GetMyPunchStatusQuery query, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        if (current.EmployeeId is not { } employeeId
            || await punches.FindEmployeeForPunchAsync(employeeId, cancellationToken) is not { IsActive: true } employee)
        {
            return PunchErrors.NoEmployeeRecord;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var today = BusinessTime.Today(nowUtc);
        var calendar = new CalendarService(await calendars.LoadAsync([employee.Id], today, today, cancellationToken));
        var day = calendar.GetDay(employee.Id, today);

        var last = await punches.FindLatestAsync(employee.Id, nowUtc - GetMyPunchStatusQuery.OpenPunchLookback, cancellationToken);
        var geofence = employee.WorkLocation.GetGeofence();

        return new MyPunchStatusDto(
            employee.ToRef(),
            nowUtc,
            today,
            day.DayType,
            day.Holiday?.Name,
            day.Shift?.ToDto(),
            new PunchLocationDto(
                employee.WorkLocation.Code,
                employee.WorkLocation.Name,
                geofence is null ? null : new GeofenceDto(geofence.Center.Latitude, geofence.Center.Longitude, geofence.RadiusMeters)),
            last is { PunchType: PunchType.In } ? last.ToDto() : null,
            last?.ToDto());
    }
}
