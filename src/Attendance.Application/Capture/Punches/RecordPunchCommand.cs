using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Periods;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using Attendance.Shared.Results;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace Attendance.Application.Capture.Punches;

/// <summary>
/// The caller punches in or out from a browser or phone (FR-3.1). The time is the server's clock when the
/// request arrives; the command has no time field, so a client can't supply one. If the caller's work
/// location has a geofence, the punch must carry a location inside it (FR-3.2).
/// </summary>
/// <param name="Source">Web or Mobile; the other sources are for imports and HR entries.</param>
/// <param name="Latitude">Where the punch was made, if the client shares its location; given with <paramref name="Longitude"/> or not at all.</param>
/// <param name="IpAddress">The client address, set by the API from the connection.</param>
public sealed record RecordPunchCommand(
    PunchType PunchType,
    PunchSource Source,
    decimal? Latitude,
    decimal? Longitude,
    string IpAddress)
    : ICommand<Result<PunchDto>>
{
    // Coordinates are personal data: keep them out of logs.
    public override string ToString() => $"{nameof(RecordPunchCommand)} {{ PunchType = {PunchType}, Source = {Source} }}";
}

internal sealed class RecordPunchCommandValidator : AbstractValidator<RecordPunchCommand>
{
    public RecordPunchCommandValidator()
    {
        RuleFor(c => c.PunchType)
            .Must(t => t is PunchType.In or PunchType.Out)
            .WithMessage("'{PropertyName}' must be In or Out.");
        RuleFor(c => c.Source)
            .Must(s => s is PunchSource.Web or PunchSource.Mobile)
            .WithMessage("'{PropertyName}' must be Web or Mobile.");

        RuleFor(c => c.Latitude)
            .NotNull().When(c => c.Longitude is not null)
            .WithMessage("Give the latitude with the longitude.")
            .InclusiveBetween(-90m, 90m);
        RuleFor(c => c.Longitude)
            .NotNull().When(c => c.Latitude is not null)
            .WithMessage("Give the longitude with the latitude.")
            .InclusiveBetween(-180m, 180m);

        RuleFor(c => c.IpAddress).NotEmpty().MaximumLength(PunchLog.IpAddressMaxLength);
    }
}

internal sealed class RecordPunchCommandHandler(
    IPunchLogRepository punches,
    IUserContextService userContext,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<RecordPunchCommandHandler> logger)
    : ICommandHandler<RecordPunchCommand, Result<PunchDto>>
{
    public async Task<Result<PunchDto>> HandleAsync(RecordPunchCommand command, CancellationToken cancellationToken)
    {
        // Self-service only: the punch is always the caller's own.
        var current = await userContext.GetCurrentAsync(cancellationToken);
        if (current.EmployeeId is not { } employeeId
            || await punches.FindEmployeeForPunchAsync(employeeId, cancellationToken) is not { IsActive: true } employee)
        {
            return PunchErrors.NoEmployeeRecord;
        }

        var location = command is { Latitude: { } latitude, Longitude: { } longitude } ? new GeoPoint(latitude, longitude) : null;
        var geofence = employee.WorkLocation.GetGeofence();
        var outcome = GeofenceCheck.Evaluate(geofence, location);
        switch (outcome)
        {
            case GeofenceOutcome.LocationMissing:
                logger.LogInformation("Punch refused for employee {EmployeeId}: no location at a geofenced work location", employee.PublicId);
                return PunchErrors.LocationRequired;

            case GeofenceOutcome.Outside:
                // The distance, not the coordinates: enough to tell GPS drift from a punch made elsewhere.
                logger.LogInformation(
                    "Punch refused for employee {EmployeeId}: {DistanceMeters:0} m from the work location, radius {RadiusMeters} m",
                    employee.PublicId, geofence!.DistanceMeters(location!), geofence.RadiusMeters);
                return PunchErrors.OutsideGeofence;
        }

        // FR-10.1: a locked month takes no more punches. Only a month that has ended can be locked, so this is a
        // safety net for a clock or lock gone wrong, not an everyday refusal.
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (await periodLocks.CheckUnlockedAsync(BusinessTime.Today(nowUtc), "a punch", cancellationToken) is { } locked)
        {
            return locked;
        }

        var punch = PunchLog.Capture(
            employee,
            nowUtc,
            command.PunchType,
            command.Source,
            location,
            outcome.ToIsWithinGeofence(),
            command.IpAddress);
        punches.Add(punch);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return punch.ToDto();
    }
}
