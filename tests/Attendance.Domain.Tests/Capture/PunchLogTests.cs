using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using FluentAssertions;

namespace Attendance.Domain.Tests.Capture;

/// <summary>Raw punches (FR-3.1, FR-3.3, FR-3.4): what a punch records, and that it has nothing to change.</summary>
public sealed class PunchLogTests
{
    private static readonly Employee Rafiq = CaptureTestData.Employee(7);

    // 02:58 UTC is 08:58 in Dhaka (UTC+6, no daylight saving).
    private static readonly DateTime ServerTime = new(2026, 11, 27, 2, 58, 12, DateTimeKind.Utc);

    [Fact]
    public void A_live_punch_records_the_server_time_in_UTC_and_Dhaka_local_time()
    {
        var punch = PunchLog.Capture(Rafiq, ServerTime, PunchType.In, PunchSource.Mobile, new GeoPoint(23.8103m, 90.4125m), true, "203.0.113.9");

        punch.EmployeeId.Should().Be(7);
        punch.PunchTimeUtc.Should().Be(ServerTime);
        punch.PunchTimeLocal.Should().Be(new DateTime(2026, 11, 27, 8, 58, 12));
        punch.PunchTimeLocal.Kind.Should().Be(DateTimeKind.Unspecified);
        punch.PunchType.Should().Be(PunchType.In);
        punch.Source.Should().Be(PunchSource.Mobile);
        punch.Latitude.Should().Be(23.8103m);
        punch.Longitude.Should().Be(90.4125m);
        punch.IsWithinGeofence.Should().BeTrue();
        punch.ExternalRef.Should().BeNull();
        punch.DeviceId.Should().BeNull();
    }

    [Fact]
    public void A_punch_late_in_the_UTC_day_is_on_the_next_Dhaka_date()
    {
        var punch = PunchLog.Capture(
            Rafiq, new DateTime(2026, 11, 27, 19, 30, 0, DateTimeKind.Utc), PunchType.Out, PunchSource.Web, null, null, "10.0.0.1");

        punch.PunchTimeLocal.Should().Be(new DateTime(2026, 11, 28, 1, 30, 0));
    }

    [Fact]
    public void A_live_punch_is_in_or_out_from_the_web_or_a_phone()
    {
        var unknown = () => PunchLog.Capture(Rafiq, ServerTime, PunchType.Unknown, PunchSource.Web, null, null, "10.0.0.1");
        var fromDevice = () => PunchLog.Capture(Rafiq, ServerTime, PunchType.In, PunchSource.Import, null, null, "10.0.0.1");

        unknown.Should().Throw<ArgumentException>();
        fromDevice.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_punch_outside_the_geofence_is_never_created()
    {
        var outside = () => PunchLog.Capture(Rafiq, ServerTime, PunchType.In, PunchSource.Mobile, new GeoPoint(23.9m, 90.4m), false, "10.0.0.1");

        outside.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_punch_time_must_be_UTC()
    {
        var local = () => PunchLog.Capture(
            Rafiq, DateTime.SpecifyKind(ServerTime, DateTimeKind.Unspecified), PunchType.In, PunchSource.Web, null, null, "10.0.0.1");

        local.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void An_imported_punch_keeps_its_device_and_external_reference()
    {
        var punch = PunchLog.Import(7, ServerTime, PunchType.Unknown, "GATE-1", "GATE-1:100245", "10.0.0.1");

        punch.Source.Should().Be(PunchSource.Import);
        punch.PunchType.Should().Be(PunchType.Unknown);
        punch.DeviceId.Should().Be("GATE-1");
        punch.ExternalRef.Should().Be("GATE-1:100245");
        punch.IsWithinGeofence.Should().BeNull();
        punch.PunchTimeLocal.Should().Be(new DateTime(2026, 11, 27, 8, 58, 12));
    }

    [Fact]
    public void An_imported_punch_needs_an_external_reference()
    {
        var missing = () => PunchLog.Import(7, ServerTime, PunchType.In, null, " ", "10.0.0.1");
        var tooLong = () => PunchLog.Import(7, ServerTime, PunchType.In, null, new string('x', PunchLog.ExternalRefMaxLength + 1), "10.0.0.1");

        missing.Should().Throw<ArgumentException>();
        tooLong.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Device_record_ids_are_kept_apart_per_device()
    {
        PunchLog.ToExternalRef("GATE-1", "1001").Should().Be("GATE-1:1001");
        PunchLog.ToExternalRef("GATE-2", "1001").Should().Be("GATE-2:1001");
        PunchLog.ToExternalRef(null, "1001").Should().Be("1001");
    }

    [Fact]
    public void A_punch_has_no_public_setter_and_no_way_to_change_it()
    {
        // FR-3.4: everything a punch records is fixed at creation; it is append-only, not soft-deletable.
        typeof(PunchLog).GetProperties().Where(p => p.SetMethod?.IsPublic == true).Should().BeEmpty();
        typeof(PunchLog).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .Should().BeEmpty();
        typeof(IAppendOnly).IsAssignableFrom(typeof(PunchLog)).Should().BeTrue();
        typeof(ISoftDeletable).IsAssignableFrom(typeof(PunchLog)).Should().BeFalse();
    }

    [Fact]
    public void Business_time_converts_between_UTC_and_Dhaka()
    {
        BusinessTime.ToLocal(ServerTime).Should().Be(new DateTime(2026, 11, 27, 8, 58, 12));
        BusinessTime.ToUtc(new DateTime(2026, 11, 27, 8, 58, 12)).Should().Be(ServerTime);
        BusinessTime.ToUtc(new DateTime(2026, 11, 27, 8, 58, 12)).Kind.Should().Be(DateTimeKind.Utc);
        BusinessTime.Today(new DateTime(2026, 11, 27, 18, 0, 0, DateTimeKind.Utc)).Should().Be(new DateOnly(2026, 11, 28));
    }
}
