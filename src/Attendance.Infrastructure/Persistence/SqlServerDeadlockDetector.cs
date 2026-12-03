using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Microsoft.Data.SqlClient;

namespace Attendance.Infrastructure.Persistence;

/// <summary>SQL Server error 1205 anywhere in the chain (EF wraps it), or a save that <see cref="UnitOfWork"/> already translated.</summary>
internal sealed class SqlServerDeadlockDetector : IDeadlockDetector
{
    internal const int DeadlockVictim = 1205;

    public bool IsDeadlock(Exception exception) => Contains(exception);

    internal static bool Contains(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is TransientConflictException or SqlException { Number: DeadlockVictim })
            {
                return true;
            }
        }

        return false;
    }
}
