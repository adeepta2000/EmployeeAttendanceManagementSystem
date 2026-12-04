using Attendance.Domain.Common;

namespace Attendance.Domain.Settings;

/// <summary>
/// A stored system setting (spec §3.2 AppSettings, screen 36). Only settings someone changed have a row: an absent
/// row means the catalog default (<see cref="SystemSettings"/>). Rows are master data: they are updated, never deleted.
/// </summary>
public sealed class AppSetting : BaseEntity
{
    public const int KeyMaxLength = 100;
    public const int ValueMaxLength = 500;
    public const int DescriptionMaxLength = 250;

    private AppSetting()
    {
    }

    /// <summary>A key of the <see cref="SystemSettings"/> catalog, such as <c>shift.defaultGraceInMinutes</c>.</summary>
    public string Key { get; private set; } = string.Empty;

    /// <summary>The value in invariant text form (<c>10</c>, <c>true</c>).</summary>
    public string Value { get; private set; } = string.Empty;

    public SettingDataType DataType { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Always false so far: no setting in the catalog is a secret (secrets live in configuration, §2.6).</summary>
    public bool IsEncrypted { get; private set; }

    public static AppSetting Create(SettingDefinition definition, string value) => new()
    {
        Key = definition.Key,
        Value = value,
        DataType = definition.DataType,
        Description = definition.Description,
    };

    /// <returns>True if the value changed.</returns>
    public bool SetValue(string value)
    {
        if (Value == value)
        {
            return false;
        }

        Value = value;
        return true;
    }
}

/// <summary>Persisted as TINYINT, so never renumber existing members.</summary>
public enum SettingDataType : byte
{
    Integer = 1,
    Boolean = 2,
}
