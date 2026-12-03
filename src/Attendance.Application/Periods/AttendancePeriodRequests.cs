using System.Globalization;
using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Common;
using Attendance.Domain.Periods;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Periods;

public interface IAttendancePeriodRepository
{
    /// <summary>The month's row with who locked and unlocked it, or null if it was never locked. Tracked.</summary>
    Task<AttendancePeriod?> FindAsync(int year, int month, CancellationToken cancellationToken);

    /// <summary>The rows of a year, by month, with who locked and unlocked them. Not tracked.</summary>
    Task<IReadOnlyList<AttendancePeriod>> ListAsync(int year, CancellationToken cancellationToken);

    /// <summary>A display name per user: the linked employee's name, else the sign-in email.</summary>
    Task<IReadOnlyDictionary<long, string>> FindUserNamesAsync(IReadOnlyCollection<long> userIds, CancellationToken cancellationToken);

    void Add(AttendancePeriod period);
}

/// <summary>A month's lock state. A month without a row is <see cref="AttendancePeriodStatus.Open"/>.</summary>
/// <param name="LockedBy">Name of whoever locked it last.</param>
/// <param name="UnlockedBy">Name of whoever unlocked it last.</param>
/// <param name="CanLock">Whether the month has ended, so it may be locked once open.</param>
public sealed record AttendancePeriodDto(
    int Year,
    int Month,
    AttendancePeriodStatus Status,
    DateTime? LockedAtUtc,
    string? LockedBy,
    DateTime? UnlockedAtUtc,
    string? UnlockedBy,
    string? UnlockReason,
    bool CanLock);

/// <summary>HR locks a month that has ended (FR-10.1). Needs <c>period.lock</c>; the lock is audited.</summary>
public sealed record LockAttendancePeriodCommand(int Year, int Month, RequestOrigin Origin) : ICommand<Result<AttendancePeriodDto>>;

/// <summary>Unlocks a locked month (FR-10.2). Needs <c>period.unlock</c> (HRManager only) and a reason, written to the audit log.</summary>
public sealed record UnlockAttendancePeriodCommand(int Year, int Month, string Reason, RequestOrigin Origin) : ICommand<Result<AttendancePeriodDto>>;

/// <summary>The twelve months of a year with their lock state.</summary>
public sealed record ListAttendancePeriodsQuery(int Year) : IQuery<IReadOnlyList<AttendancePeriodDto>>;

internal sealed class LockAttendancePeriodCommandValidator : AbstractValidator<LockAttendancePeriodCommand>
{
    public LockAttendancePeriodCommandValidator()
    {
        RuleFor(c => c.Year).InclusiveBetween(2000, 2099);
        RuleFor(c => c.Month).InclusiveBetween(1, 12);
    }
}

internal sealed class UnlockAttendancePeriodCommandValidator : AbstractValidator<UnlockAttendancePeriodCommand>
{
    public UnlockAttendancePeriodCommandValidator()
    {
        RuleFor(c => c.Year).InclusiveBetween(2000, 2099);
        RuleFor(c => c.Month).InclusiveBetween(1, 12);
        RuleFor(c => c.Reason)
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithMessage("Say why the month is being unlocked.")
            .MaximumLength(AttendancePeriod.UnlockReasonMaxLength);
    }
}

internal sealed class ListAttendancePeriodsQueryValidator : AbstractValidator<ListAttendancePeriodsQuery>
{
    public ListAttendancePeriodsQueryValidator()
    {
        RuleFor(q => q.Year).InclusiveBetween(2000, 2099);
    }
}

internal sealed class LockAttendancePeriodCommandHandler(
    IAttendancePeriodRepository periods,
    IUserContextService userContext,
    AuditTrail audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<LockAttendancePeriodCommand, Result<AttendancePeriodDto>>
{
    public async Task<Result<AttendancePeriodDto>> HandleAsync(LockAttendancePeriodCommand command, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var today = BusinessTime.Today(nowUtc);
        var current = await userContext.GetCurrentAsync(cancellationToken);

        var period = await periods.FindAsync(command.Year, command.Month, cancellationToken);
        if (period?.IsLocked == true)
        {
            return PeriodErrors.AlreadyLocked;
        }

        if (new DateOnly(command.Year, command.Month, 1).AddMonths(1) > today)
        {
            return PeriodErrors.NotEnded;
        }

        var previous = period?.Status ?? AttendancePeriodStatus.Open;
        if (period is null)
        {
            period = AttendancePeriod.Lock(command.Year, command.Month, current.UserId, nowUtc, today);
            periods.Add(period);
        }
        else
        {
            period.Lock(current.UserId, nowUtc, today);
        }

        await audit.RecordAsync(
            nameof(AttendancePeriod),
            AttendancePeriodDtos.Key(command.Year, command.Month),
            "Lock",
            new { Status = previous },
            new { period.Status, period.LockedAtUtc },
            command.Origin,
            cancellationToken);

        // A concurrent lock of the same month loses on the unique (Year, Month) index or the Status token: a 409.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await AttendancePeriodDtos.ToDtoAsync(period, periods, today, cancellationToken);
    }
}

internal sealed class UnlockAttendancePeriodCommandHandler(
    IAttendancePeriodRepository periods,
    IUserContextService userContext,
    AuditTrail audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<UnlockAttendancePeriodCommand, Result<AttendancePeriodDto>>
{
    public async Task<Result<AttendancePeriodDto>> HandleAsync(UnlockAttendancePeriodCommand command, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var current = await userContext.GetCurrentAsync(cancellationToken);

        var period = await periods.FindAsync(command.Year, command.Month, cancellationToken);
        if (period is not { IsLocked: true })
        {
            return PeriodErrors.NotLocked;
        }

        var before = new { period.Status, period.LockedAtUtc };
        period.Unlock(current.UserId, nowUtc, command.Reason);

        await audit.RecordAsync(
            nameof(AttendancePeriod),
            AttendancePeriodDtos.Key(command.Year, command.Month),
            "Unlock",
            before,
            new { period.Status, period.UnlockedAtUtc, Reason = period.UnlockReason },
            command.Origin,
            cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await AttendancePeriodDtos.ToDtoAsync(period, periods, BusinessTime.Today(nowUtc), cancellationToken);
    }
}

internal sealed class ListAttendancePeriodsQueryHandler(IAttendancePeriodRepository periods, TimeProvider timeProvider)
    : IQueryHandler<ListAttendancePeriodsQuery, IReadOnlyList<AttendancePeriodDto>>
{
    public async Task<IReadOnlyList<AttendancePeriodDto>> HandleAsync(ListAttendancePeriodsQuery query, CancellationToken cancellationToken)
    {
        var today = BusinessTime.Today(timeProvider.GetUtcNow().UtcDateTime);
        var rows = (await periods.ListAsync(query.Year, cancellationToken)).ToDictionary(p => p.Month);
        var names = await periods.FindUserNamesAsync(
            [.. rows.Values.SelectMany(p => new[] { p.LockedById, p.UnlockedById }).OfType<long>().Distinct()],
            cancellationToken);

        return [.. Enumerable.Range(1, 12).Select(month => rows.TryGetValue(month, out var period)
            ? AttendancePeriodDtos.ToDto(period, names, today)
            : AttendancePeriodDtos.Open(query.Year, month, today))];
    }
}

internal static class AttendancePeriodDtos
{
    /// <summary>The audit log's entity ID for a month: <c>2026-11</c>.</summary>
    public static string Key(int year, int month) => string.Create(CultureInfo.InvariantCulture, $"{year:D4}-{month:D2}");

    public static AttendancePeriodDto Open(int year, int month, DateOnly today) =>
        new(year, month, AttendancePeriodStatus.Open, null, null, null, null, null, HasEnded(year, month, today));

    public static AttendancePeriodDto ToDto(AttendancePeriod period, IReadOnlyDictionary<long, string> names, DateOnly today) => new(
        period.Year,
        period.Month,
        period.Status,
        period.LockedAtUtc,
        period.LockedById is { } locker ? names.GetValueOrDefault(locker) : null,
        period.UnlockedAtUtc,
        period.UnlockedById is { } unlocker ? names.GetValueOrDefault(unlocker) : null,
        period.UnlockReason,
        HasEnded(period.Year, period.Month, today));

    public static async Task<AttendancePeriodDto> ToDtoAsync(
        AttendancePeriod period, IAttendancePeriodRepository periods, DateOnly today, CancellationToken cancellationToken)
    {
        var names = await periods.FindUserNamesAsync(
            [.. new[] { period.LockedById, period.UnlockedById }.OfType<long>().Distinct()], cancellationToken);
        return ToDto(period, names, today);
    }

    private static bool HasEnded(int year, int month, DateOnly today) => new DateOnly(year, month, 1).AddMonths(1) <= today;
}
