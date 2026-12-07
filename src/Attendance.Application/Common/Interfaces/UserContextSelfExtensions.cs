namespace Attendance.Application.Common.Interfaces;

/// <summary>
/// Separation-of-duties checks: a write that would change the caller's own pay-relevant record is refused even
/// when their scope includes it (company scope does, and so does self + reporting tree).
/// </summary>
public static class UserContextSelfExtensions
{
    /// <summary>Whether <paramref name="employeeId"/> is the caller's own employee record.</summary>
    public static async Task<bool> IsSelfAsync(this IUserContextService userContext, long employeeId, CancellationToken cancellationToken) =>
        (await userContext.GetCurrentAsync(cancellationToken)).EmployeeId == employeeId;

    /// <summary>Whether the caller's own employee record is among <paramref name="employeeIds"/>.</summary>
    public static async Task<bool> IncludesSelfAsync(
        this IUserContextService userContext, IEnumerable<long> employeeIds, CancellationToken cancellationToken) =>
        (await userContext.GetCurrentAsync(cancellationToken)).EmployeeId is { } self && employeeIds.Contains(self);
}
