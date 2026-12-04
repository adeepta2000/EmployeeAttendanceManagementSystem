using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Common;
using Attendance.Domain.Settings;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Settings;

public interface IAppSettingRepository
{
    /// <summary>Every stored setting. Tracked.</summary>
    Task<IReadOnlyList<AppSetting>> ListAsync(CancellationToken cancellationToken);

    void Add(AppSetting setting);
}

/// <summary>Reads settings with their defaults filled in, once per scope.</summary>
public interface ISystemSettingsReader
{
    Task<int> GetIntAsync(string key, CancellationToken cancellationToken);

    Task<bool> GetBoolAsync(string key, CancellationToken cancellationToken);
}

/// <summary>One setting as the screen shows it.</summary>
/// <param name="IsDefault">No one has changed it: <see cref="Value"/> is the catalog default.</param>
public sealed record SystemSettingDto(
    string Key, string Group, SettingDataType DataType, string Value, string DefaultValue, bool IsDefault, string Description, int? Min, int? Max);

/// <param name="TimeZone">The business time zone (fixed: stored business dates depend on it).</param>
public sealed record SystemSettingsDto(string TimeZone, IReadOnlyList<SystemSettingDto> Settings);

/// <summary>Every setting with its current value (screen 36). Any signed-in user may read them: none is a secret.</summary>
public sealed record GetSystemSettingsQuery : IQuery<SystemSettingsDto>;

/// <summary>
/// Changes some settings at once (screen 36). Needs <c>settings.write</c>. Each change is audited (FR-12.1).
/// </summary>
/// <param name="Values">Key to new value, in text form (<c>10</c>, <c>true</c>).</param>
public sealed record UpdateSystemSettingsCommand(IReadOnlyDictionary<string, string> Values) : ICommand<Result<SystemSettingsDto>>;

public static class SettingErrors
{
    public static Error Unknown(string key) => new("settings.unknown_key", $"There is no setting called '{key}'.", ErrorType.Validation);

    public static Error Invalid(SettingDefinition definition) => new(
        "settings.invalid_value",
        definition.DataType == SettingDataType.Integer
            ? $"'{definition.Key}' must be a whole number from {definition.Min} to {definition.Max}."
            : $"'{definition.Key}' must be true or false.",
        ErrorType.Validation);
}

internal sealed class GetSystemSettingsQueryValidator : AbstractValidator<GetSystemSettingsQuery>;

internal sealed class UpdateSystemSettingsCommandValidator : AbstractValidator<UpdateSystemSettingsCommand>
{
    public UpdateSystemSettingsCommandValidator()
    {
        RuleFor(c => c.Values).NotEmpty().Must(v => v is null || v.Count <= SystemSettings.All.Count);
    }
}

internal sealed class GetSystemSettingsQueryHandler(IAppSettingRepository settings) : IQueryHandler<GetSystemSettingsQuery, SystemSettingsDto>
{
    public async Task<SystemSettingsDto> HandleAsync(GetSystemSettingsQuery query, CancellationToken cancellationToken) =>
        SystemSettingDtos.Build(await settings.ListAsync(cancellationToken));
}

internal sealed class UpdateSystemSettingsCommandHandler(IAppSettingRepository settings, IUnitOfWork unitOfWork)
    : ICommandHandler<UpdateSystemSettingsCommand, Result<SystemSettingsDto>>
{
    public async Task<Result<SystemSettingsDto>> HandleAsync(UpdateSystemSettingsCommand command, CancellationToken cancellationToken)
    {
        // Check everything before changing anything: one bad value leaves every setting as it was.
        var changes = new List<(SettingDefinition Definition, string Value)>();
        foreach (var (key, value) in command.Values)
        {
            if (SystemSettings.Find(key) is not { } definition)
            {
                return SettingErrors.Unknown(key);
            }

            if (definition.Normalize(value) is not { } normalized)
            {
                return SettingErrors.Invalid(definition);
            }

            changes.Add((definition, normalized));
        }

        var stored = (await settings.ListAsync(cancellationToken)).ToDictionary(s => s.Key, StringComparer.Ordinal);
        var changed = false;
        foreach (var (definition, value) in changes)
        {
            if (stored.TryGetValue(definition.Key, out var setting))
            {
                changed |= setting.SetValue(value);
            }
            else if (value != definition.DefaultValue)
            {
                var added = AppSetting.Create(definition, value);
                settings.Add(added);
                stored[definition.Key] = added;
                changed = true;
            }
        }

        if (changed)
        {
            // Two admins saving the same new key at once: the unique key refuses the second (a 409).
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return SystemSettingDtos.Build([.. stored.Values]);
    }
}

internal sealed class SystemSettingsReader(IAppSettingRepository settings) : ISystemSettingsReader
{
    private IReadOnlyDictionary<string, string>? _values;

    public async Task<int> GetIntAsync(string key, CancellationToken cancellationToken) =>
        int.Parse(await GetAsync(key, cancellationToken), System.Globalization.CultureInfo.InvariantCulture);

    public async Task<bool> GetBoolAsync(string key, CancellationToken cancellationToken) =>
        bool.Parse(await GetAsync(key, cancellationToken));

    private async Task<string> GetAsync(string key, CancellationToken cancellationToken)
    {
        var definition = SystemSettings.Find(key) ?? throw new ArgumentException($"Unknown setting '{key}'.", nameof(key));
        _values ??= (await settings.ListAsync(cancellationToken)).ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal);

        // A stored value the catalog no longer accepts (its range narrowed) falls back to the default.
        return _values.TryGetValue(key, out var value) && definition.Normalize(value) is { } valid ? valid : definition.DefaultValue;
    }
}

internal static class SystemSettingDtos
{
    public static SystemSettingsDto Build(IReadOnlyCollection<AppSetting> stored)
    {
        var values = stored.ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal);
        return new SystemSettingsDto(
            BusinessTime.TimeZoneId,
            [.. SystemSettings.All.Select(d =>
            {
                var value = values.TryGetValue(d.Key, out var v) && d.Normalize(v) is { } valid ? valid : d.DefaultValue;
                return new SystemSettingDto(d.Key, d.Group, d.DataType, value, d.DefaultValue, value == d.DefaultValue, d.Description, d.Min, d.Max);
            })]);
    }
}
