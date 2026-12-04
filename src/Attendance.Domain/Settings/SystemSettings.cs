using System.Globalization;
using Attendance.Domain.Common;

namespace Attendance.Domain.Settings;

/// <summary>One setting of the catalog: its key, type, default, allowed range and what it does.</summary>
/// <param name="Min">Integers only: the smallest value allowed.</param>
/// <param name="Max">Integers only: the largest value allowed.</param>
public sealed record SettingDefinition(
    string Key, string Group, SettingDataType DataType, string DefaultValue, string Description, int? Min = null, int? Max = null)
{
    /// <summary>The value in its stored form, or null when it isn't a valid value of this setting.</summary>
    public string? Normalize(string? value)
    {
        var text = value?.Trim();
        switch (DataType)
        {
            case SettingDataType.Integer:
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                    || number < (Min ?? int.MinValue) || number > (Max ?? int.MaxValue))
                {
                    return null;
                }

                return number.ToString(CultureInfo.InvariantCulture);
            case SettingDataType.Boolean:
                return bool.TryParse(text, out var flag) ? (flag ? "true" : "false") : null;
            default:
                return null;
        }
    }
}

/// <summary>
/// The system settings catalog (spec §3.1 screen 36: grace defaults, timezone, notification toggles). Every setting is
/// defined once here, like the permission catalog. OT rules are their own effective-dated table (FR-5.1), not settings,
/// and the timezone is fixed (<see cref="BusinessTime.TimeZoneId"/>): business dates already stored depend on it.
/// </summary>
public static class SystemSettings
{
    public static class Groups
    {
        public const string ShiftDefaults = "shiftDefaults";
        public const string Notifications = "notifications";
    }

    public static class Keys
    {
        public const string DefaultGraceInMinutes = "shift.defaultGraceInMinutes";
        public const string DefaultGraceOutMinutes = "shift.defaultGraceOutMinutes";
        public const string DefaultPunchWindowBeforeMinutes = "shift.defaultPunchWindowBeforeMinutes";
        public const string DefaultPunchWindowAfterMinutes = "shift.defaultPunchWindowAfterMinutes";

        public const string EmailLeave = "notifications.email.leave";
        public const string EmailRegularization = "notifications.email.regularization";
        public const string EmailOvertime = "notifications.email.overtime";
        public const string ProcessingNotices = "notifications.processing";
    }

    /// <summary>Every setting, in display order.</summary>
    public static IReadOnlyList<SettingDefinition> All { get; } =
    [
        new(Keys.DefaultGraceInMinutes, Groups.ShiftDefaults, SettingDataType.Integer, "10",
            "Late-arrival grace a new shift starts with (BR-03). Existing shifts keep their own.", 0, 120),
        new(Keys.DefaultGraceOutMinutes, Groups.ShiftDefaults, SettingDataType.Integer, "5",
            "Early-leaving grace a new shift starts with. Existing shifts keep their own.", 0, 120),
        new(Keys.DefaultPunchWindowBeforeMinutes, Groups.ShiftDefaults, SettingDataType.Integer, "120",
            "How long before a new shift's start a punch counts for it.", 0, 720),
        new(Keys.DefaultPunchWindowAfterMinutes, Groups.ShiftDefaults, SettingDataType.Integer, "240",
            "How long after a new shift's end a punch counts for it.", 0, 720),

        new(Keys.EmailLeave, Groups.Notifications, SettingDataType.Boolean, "true",
            "Email leave applications to their approver, and decisions to the applicant (FR-11.1)."),
        new(Keys.EmailRegularization, Groups.Notifications, SettingDataType.Boolean, "true",
            "Email regularization requests to their approver (FR-11.1)."),
        new(Keys.EmailOvertime, Groups.Notifications, SettingDataType.Boolean, "true",
            "Email the overtime digest to approvers (FR-11.2)."),
        new(Keys.ProcessingNotices, Groups.Notifications, SettingDataType.Boolean, "true",
            "Tell the requester when a processing run ends, and HR when a whole month is processed (in-app)."),
    ];

    private static readonly Dictionary<string, SettingDefinition> ByKey = All.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public static SettingDefinition? Find(string key) => ByKey.GetValueOrDefault(key);
}
