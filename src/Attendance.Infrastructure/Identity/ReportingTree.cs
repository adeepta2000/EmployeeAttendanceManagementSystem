using Attendance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Identity;

internal static class ReportingTree
{
    /// <summary>
    /// Internal IDs of everyone who reports to <paramref name="managerEmployeeId"/>, directly or indirectly, inactive
    /// employees included (FR-1.5); never the manager. Breadth-first, one query per management level. The visited set
    /// ends the walk even if bad data puts someone in their own reporting chain.
    /// </summary>
    public static async Task<HashSet<long>> LoadAsync(AttendanceDbContext db, long managerEmployeeId, CancellationToken cancellationToken)
    {
        var tree = new HashSet<long>();
        var managers = new List<long> { managerEmployeeId };
        while (managers.Count > 0)
        {
            var reports = await db.Employees.AsNoTracking()
                .Where(e => e.ReportingManagerId.HasValue && managers.Contains(e.ReportingManagerId.Value))
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);

            managers = reports.Where(id => id != managerEmployeeId && tree.Add(id)).ToList();
        }

        return tree;
    }
}
