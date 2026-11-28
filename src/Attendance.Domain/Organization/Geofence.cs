namespace Attendance.Domain.Organization;

/// <summary>A point on the earth, in decimal degrees (WGS 84), stored to six decimal places (about 0.1 m).</summary>
public sealed record GeoPoint
{
    public const int Decimals = 6;

    /// <exception cref="ArgumentOutOfRangeException">Latitude outside ±90 or longitude outside ±180.</exception>
    public GeoPoint(decimal latitude, decimal longitude)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(latitude, -90m);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(latitude, 90m);
        ArgumentOutOfRangeException.ThrowIfLessThan(longitude, -180m);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(longitude, 180m);

        Latitude = Math.Round(latitude, Decimals);
        Longitude = Math.Round(longitude, Decimals);
    }

    public decimal Latitude { get; }

    public decimal Longitude { get; }

    public static bool IsValid(decimal latitude, decimal longitude) =>
        latitude is >= -90m and <= 90m && longitude is >= -180m and <= 180m;
}

/// <summary>A circle around a work location inside which web and mobile punches are accepted (FR-3.2).</summary>
public sealed record Geofence(GeoPoint Center, int RadiusMeters)
{
    // Mean earth radius (IUGG). The haversine formula on a sphere is within 0.5% of the ellipsoid, a few
    // metres at most for a radius of a few hundred, far below phone GPS error.
    private const double EarthRadiusMeters = 6_371_008.8;

    /// <summary>The great-circle distance from the centre to <paramref name="point"/>, in metres.</summary>
    public double DistanceMeters(GeoPoint point)
    {
        var lat1 = ToRadians(Center.Latitude);
        var lat2 = ToRadians(point.Latitude);
        var dLat = lat2 - lat1;
        var dLon = ToRadians(point.Longitude) - ToRadians(Center.Longitude);

        var h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>True when <paramref name="point"/> is inside the circle or on its edge.</summary>
    public bool Contains(GeoPoint point) => DistanceMeters(point) <= RadiusMeters;

    private static double ToRadians(decimal degrees) => (double)degrees * Math.PI / 180;
}
