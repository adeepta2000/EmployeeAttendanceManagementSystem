namespace Attendance.Domain.Common;

/// <summary>
/// The company's time zone. Instants are stored in UTC; business dates and wall-clock times (shift times,
/// a punch's local time, the attendance date) are Asia/Dhaka.
/// </summary>
public static class BusinessTime
{
    public const string TimeZoneId = "Asia/Dhaka";

    public static TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);

    /// <summary>The Asia/Dhaka wall-clock time of a UTC instant, as <see cref="DateTimeKind.Unspecified"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="utc"/> isn't <see cref="DateTimeKind.Utc"/>.</exception>
    public static DateTime ToLocal(DateTime utc)
    {
        if (utc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The instant must be UTC.", nameof(utc));
        }

        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, Zone), DateTimeKind.Unspecified);
    }

    /// <summary>The UTC instant of an Asia/Dhaka wall-clock time.</summary>
    /// <exception cref="ArgumentException"><paramref name="local"/> is <see cref="DateTimeKind.Utc"/> or <see cref="DateTimeKind.Local"/>.</exception>
    public static DateTime ToUtc(DateTime local)
    {
        if (local.Kind != DateTimeKind.Unspecified)
        {
            throw new ArgumentException("The wall-clock time must have no time zone (DateTimeKind.Unspecified).", nameof(local));
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
    }

    /// <summary>The Asia/Dhaka date of a UTC instant.</summary>
    public static DateOnly Today(DateTime utcNow) => DateOnly.FromDateTime(ToLocal(utcNow));
}
