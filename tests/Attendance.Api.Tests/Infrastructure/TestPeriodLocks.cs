using System.Collections.Concurrent;
using Attendance.Application.Common.Interfaces;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>
/// Stands in for the period-lock module (FR-10.1), which isn't built yet: a test locks a month of its own and
/// checks that leave can't touch it (BR-08). Tests share the app, so lock a month no other test uses.
/// </summary>
public sealed class TestPeriodLocks : IAttendancePeriodLocks
{
    private readonly ConcurrentDictionary<(int Year, int Month), bool> _locked = new();

    public void Lock(int year, int month) => _locked[(year, month)] = true;

    public void Unlock(int year, int month) => _locked.TryRemove((year, month), out _);

    public Task<IReadOnlyList<DateOnly>> FindLockedDatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var dates = new List<DateOnly>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (_locked.ContainsKey((date.Year, date.Month)))
            {
                dates.Add(date);
            }
        }

        return Task.FromResult<IReadOnlyList<DateOnly>>(dates);
    }
}
