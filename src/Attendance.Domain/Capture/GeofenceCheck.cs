using Attendance.Domain.Organization;

namespace Attendance.Domain.Capture;

/// <summary>The outcome of checking a web or mobile punch against the work location's geofence (FR-3.2).</summary>
public enum GeofenceOutcome
{
    /// <summary>The location has no geofence: the punch is accepted wherever it was made.</summary>
    NotConfigured,

    Inside,

    Outside,

    /// <summary>The location has a geofence but the punch carried no location, so it can't be accepted.</summary>
    LocationMissing,
}

public static class GeofenceCheck
{
    /// <summary>
    /// Checks a punch made at <paramref name="location"/> (null if the client shared none) against
    /// <paramref name="geofence"/> (null if the work location has none).
    /// </summary>
    public static GeofenceOutcome Evaluate(Geofence? geofence, GeoPoint? location) =>
        (geofence, location) switch
        {
            (null, _) => GeofenceOutcome.NotConfigured,
            (_, null) => GeofenceOutcome.LocationMissing,
            ({ } fence, { } point) when fence.Contains(point) => GeofenceOutcome.Inside,
            _ => GeofenceOutcome.Outside,
        };

    /// <summary>
    /// The value stored in <see cref="PunchLog.IsWithinGeofence"/> for an accepted punch: true when it was
    /// checked, null when there was no geofence.
    /// </summary>
    /// <exception cref="ArgumentException">The outcome refuses the punch.</exception>
    public static bool? ToIsWithinGeofence(this GeofenceOutcome outcome) => outcome switch
    {
        GeofenceOutcome.NotConfigured => null,
        GeofenceOutcome.Inside => true,
        _ => throw new ArgumentException($"A punch with outcome {outcome} is refused.", nameof(outcome)),
    };
}
