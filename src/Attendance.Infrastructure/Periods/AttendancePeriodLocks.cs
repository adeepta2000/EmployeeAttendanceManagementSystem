using Attendance.Application.Common.Interfaces;
using Attendance.Domain.Periods;
using Attendance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Periods;

/// <summary>The locked months (FR-10.1), read from AttendancePeriods: one small query per check.</summary>
internal sealed class AttendancePeriodLocks(AttendanceDbContext db) : IAttendancePeriodLocks
{
    public async Task<IReadOnlyList<DateOnly>> FindLockedDatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (to < from)
        {
            return [];
        }

        // Months as one number (year × 12 + month - 1), so the range is a single comparison in SQL.
        var first = (from.Year * 12) + from.Month - 1;
        var last = (to.Year * 12) + to.Month - 1;
        var locked = await db.AttendancePeriods.AsNoTracking()
            .Where(p => p.Status == AttendancePeriodStatus.Locked)
            .Where(p => (p.Year * 12) + p.Month - 1 >= first && (p.Year * 12) + p.Month - 1 <= last)
            .Select(p => new { p.Year, p.Month })
            .ToListAsync(cancellationToken);

        if (locked.Count == 0)
        {
            return [];
        }

        var months = locked.Select(m => (m.Year, m.Month)).ToHashSet();
        var dates = new List<DateOnly>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (months.Contains((date.Year, date.Month)))
            {
                dates.Add(date);
            }
        }

        return dates;
    }
}
