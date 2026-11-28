using Attendance.Domain.Capture;
using Attendance.Domain.Organization;
using FluentAssertions;

namespace Attendance.Domain.Tests.Capture;

/// <summary>The optional work-location geofence of FR-3.2.</summary>
public sealed class GeofenceTests
{
    // An invented factory gate in Dhaka.
    private static readonly GeoPoint Gate = new(23.810300m, 90.412500m);

    private static readonly Geofence Fence = new(Gate, RadiusMeters: 150);

    [Fact]
    public void The_distance_matches_the_great_circle_distance()
    {
        // 0.001° of latitude is 111.2 m anywhere on earth.
        Fence.DistanceMeters(new GeoPoint(23.811300m, 90.412500m)).Should().BeApproximately(111.2, 0.5);

        // Centre to itself.
        Fence.DistanceMeters(Gate).Should().Be(0);
    }

    [Theory]
    [InlineData(23.811300, 90.412500, true)] // ~111 m north
    [InlineData(23.811640, 90.412500, true)] // ~149 m north: just inside
    [InlineData(23.811660, 90.412500, false)] // ~151 m north: just outside
    [InlineData(23.820300, 90.412500, false)] // ~1.1 km north
    public void A_point_is_inside_up_to_the_radius(double latitude, double longitude, bool inside)
    {
        Fence.Contains(new GeoPoint((decimal)latitude, (decimal)longitude)).Should().Be(inside);
    }

    [Fact]
    public void Coordinates_are_kept_to_six_decimal_places_as_stored()
    {
        var point = new GeoPoint(23.8103004m, 90.4125006m);

        point.Should().Be(new GeoPoint(23.810300m, 90.412501m));
    }

    [Theory]
    [InlineData(90.1, 0)]
    [InlineData(-90.1, 0)]
    [InlineData(0, 180.1)]
    [InlineData(0, -180.1)]
    public void Coordinates_off_the_globe_are_refused(double latitude, double longitude)
    {
        var create = () => new GeoPoint((decimal)latitude, (decimal)longitude);

        create.Should().Throw<ArgumentOutOfRangeException>();
        GeoPoint.IsValid((decimal)latitude, (decimal)longitude).Should().BeFalse();
    }

    [Fact]
    public void A_work_location_has_a_geofence_only_with_coordinates_and_a_positive_radius()
    {
        WorkLocation Location(decimal? latitude, decimal? longitude, int? radius) =>
            new() { Code = "DHK", Name = "Dhaka Unit", Latitude = latitude, Longitude = longitude, GeofenceRadiusMeters = radius };

        Location(23.8103m, 90.4125m, 150).GetGeofence().Should().Be(new Geofence(new GeoPoint(23.8103m, 90.4125m), 150));
        Location(null, 90.4125m, 150).GetGeofence().Should().BeNull();
        Location(23.8103m, null, 150).GetGeofence().Should().BeNull();
        Location(23.8103m, 90.4125m, null).GetGeofence().Should().BeNull();
        Location(23.8103m, 90.4125m, 0).GetGeofence().Should().BeNull();
    }

    [Fact]
    public void A_punch_is_checked_only_where_there_is_a_geofence_and_needs_a_location_there()
    {
        GeofenceCheck.Evaluate(null, null).Should().Be(GeofenceOutcome.NotConfigured);
        GeofenceCheck.Evaluate(null, Gate).Should().Be(GeofenceOutcome.NotConfigured);
        GeofenceCheck.Evaluate(Fence, null).Should().Be(GeofenceOutcome.LocationMissing);
        GeofenceCheck.Evaluate(Fence, Gate).Should().Be(GeofenceOutcome.Inside);
        GeofenceCheck.Evaluate(Fence, new GeoPoint(23.8203m, 90.4125m)).Should().Be(GeofenceOutcome.Outside);
    }

    [Fact]
    public void Only_accepted_outcomes_become_a_stored_value()
    {
        GeofenceOutcome.NotConfigured.ToIsWithinGeofence().Should().BeNull();
        GeofenceOutcome.Inside.ToIsWithinGeofence().Should().BeTrue();

        var outside = () => GeofenceOutcome.Outside.ToIsWithinGeofence();
        var missing = () => GeofenceOutcome.LocationMissing.ToIsWithinGeofence();
        outside.Should().Throw<ArgumentException>();
        missing.Should().Throw<ArgumentException>();
    }
}
