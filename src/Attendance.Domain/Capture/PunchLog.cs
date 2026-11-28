using Attendance.Domain.Common;
using Attendance.Domain.Organization;

namespace Attendance.Domain.Capture;

/// <summary>
/// One raw punch, exactly as it was captured (FR-3.4). It is immutable: nothing on it can change once it
/// exists, the persistence layer refuses to update or delete it, and a database trigger refuses it too.
/// A missed or wrong punch is corrected by an <see cref="AttendanceRegularization"/> layered over the raw
/// punches, never by editing them (BR-10).
/// </summary>
/// <remarks>
/// It has no <c>IsDeleted</c> column: soft-deleting is an update, and a raw punch is never removed.
/// </remarks>
public sealed class PunchLog : BaseEntity, IHasPublicId, IAppendOnly
{
    public const int DeviceIdMaxLength = 60;
    public const int IpAddressMaxLength = 45;
    public const int ExternalRefMaxLength = 100;

    // For EF Core and the factories.
    private PunchLog()
    {
    }

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public long EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    /// <summary>The instant of the punch. For a web or mobile punch it is the server's clock, never the client's (FR-3.1).</summary>
    public DateTime PunchTimeUtc { get; private set; }

    /// <summary>The same instant as Asia/Dhaka wall-clock time, kept for reporting and for finding a day's punches.</summary>
    public DateTime PunchTimeLocal { get; private set; }

    public PunchType PunchType { get; private set; }

    public PunchSource Source { get; private set; }

    /// <summary>The biometric device that recorded an imported punch.</summary>
    public string? DeviceId { get; private set; }

    /// <summary>Where a web or mobile punch was made, if the client shared its location.</summary>
    public decimal? Latitude { get; private set; }

    public decimal? Longitude { get; private set; }

    /// <summary>
    /// True when the punch was checked against the employee's work-location geofence and passed (FR-3.2).
    /// Null when there was nothing to check: the location has no geofence, or the punch came from a device.
    /// A punch outside the geofence is refused, so it is never stored.
    /// </summary>
    public bool? IsWithinGeofence { get; private set; }

    /// <summary>The address the punch or the import was sent from.</summary>
    public string IpAddress { get; private set; } = string.Empty;

    /// <summary>
    /// The import's identity for the punch: the device record ID, prefixed with the device ID when there is
    /// one, since two devices may number their records alike. Unique per employee, so importing the same
    /// export again adds nothing (FR-3.3). Null for web and mobile punches.
    /// </summary>
    public string? ExternalRef { get; private set; }

    /// <summary>A punch in or out from a browser or phone, timestamped with the server clock (FR-3.1).</summary>
    /// <param name="employee">The employee punching; their work location's geofence was already checked.</param>
    /// <param name="serverTimeUtc">The server's clock at the time of the request.</param>
    /// <param name="isWithinGeofence">The outcome of the geofence check: true, or null when there was none.</param>
    /// <exception cref="ArgumentException">Not an In or Out punch from the web or a phone, or a time that isn't UTC.</exception>
    public static PunchLog Capture(
        Employee employee,
        DateTime serverTimeUtc,
        PunchType punchType,
        PunchSource source,
        GeoPoint? location,
        bool? isWithinGeofence,
        string ipAddress)
    {
        if (punchType is not (PunchType.In or PunchType.Out))
        {
            throw new ArgumentException("A web or mobile punch is either In or Out.", nameof(punchType));
        }

        if (source is not (PunchSource.Web or PunchSource.Mobile))
        {
            throw new ArgumentException("A live punch comes from the web or a phone.", nameof(source));
        }

        if (isWithinGeofence is false)
        {
            throw new ArgumentException("A punch outside the geofence is refused, not stored.", nameof(isWithinGeofence));
        }

        var punch = Create(employee.Id, serverTimeUtc, punchType, source, ipAddress);
        punch.Employee = employee;
        punch.Latitude = location?.Latitude;
        punch.Longitude = location?.Longitude;
        punch.IsWithinGeofence = isWithinGeofence;
        return punch;
    }

    /// <summary>A punch read from a biometric device export (FR-3.3).</summary>
    /// <param name="punchTimeUtc">The instant the device recorded.</param>
    /// <param name="externalRef">The import's identity for the punch; see <see cref="ExternalRef"/>.</param>
    /// <param name="ipAddress">The address the import was uploaded from.</param>
    /// <exception cref="ArgumentException">A missing external reference, or a time that isn't UTC.</exception>
    public static PunchLog Import(
        long employeeId,
        DateTime punchTimeUtc,
        PunchType punchType,
        string? deviceId,
        string externalRef,
        string ipAddress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalRef);
        if (externalRef.Length > ExternalRefMaxLength)
        {
            throw new ArgumentException($"An external reference is at most {ExternalRefMaxLength} characters.", nameof(externalRef));
        }

        var punch = Create(employeeId, punchTimeUtc, punchType, PunchSource.Import, ipAddress);
        punch.DeviceId = deviceId;
        punch.ExternalRef = externalRef;
        return punch;
    }

    /// <summary>
    /// The external reference stored for a device record: the record ID, prefixed with the device ID when
    /// the export names one, so records numbered alike on two devices stay apart.
    /// </summary>
    public static string ToExternalRef(string? deviceId, string recordId) =>
        string.IsNullOrEmpty(deviceId) ? recordId : $"{deviceId}:{recordId}";

    private static PunchLog Create(long employeeId, DateTime punchTimeUtc, PunchType punchType, PunchSource source, string ipAddress)
    {
        if (!Enum.IsDefined(punchType))
        {
            throw new ArgumentException("Unknown punch type.", nameof(punchType));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ipAddress);

        return new PunchLog
        {
            EmployeeId = employeeId,
            PunchTimeUtc = punchTimeUtc,
            PunchTimeLocal = BusinessTime.ToLocal(punchTimeUtc),
            PunchType = punchType,
            Source = source,
            IpAddress = ipAddress.Length <= IpAddressMaxLength ? ipAddress : ipAddress[..IpAddressMaxLength],
        };
    }
}
