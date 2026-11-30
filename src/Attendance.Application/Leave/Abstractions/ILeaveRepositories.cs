using Attendance.Application.Common.Security;
using Attendance.Application.Leave.Applications;
using Attendance.Application.Leave.Balances;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Shared.Paging;

namespace Attendance.Application.Leave.Abstractions;

// Leave types are master data and use IMasterDataRepository<LeaveType>.

/// <summary>Leave balances (FR-6.2). Lists take the caller's scope (FR-8.3) and apply it to the balance's employee.</summary>
public interface ILeaveBalanceRepository
{
    /// <summary>The employee's balances of the leave type for these years, with the leave type loaded. Tracked.</summary>
    Task<IReadOnlyList<LeaveBalance>> FindAsync(
        long employeeId, long leaveTypeId, IReadOnlyCollection<int> years, CancellationToken cancellationToken);

    /// <summary>One page of the balances inside <paramref name="scope"/> that match, by employee code then leave type code. Not tracked.</summary>
    Task<PagedResult<LeaveBalance>> ListAsync(ListLeaveBalancesQuery query, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// The active employees inside <paramref name="scope"/> employed at some point in <paramref name="year"/>,
    /// by internal ID, for opening a year's balances.
    /// </summary>
    Task<IReadOnlyList<long>> FindEmployeeIdsForYearAsync(int year, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>The balances of these leave types for a year, for every employee. Not tracked.</summary>
    Task<IReadOnlyList<LeaveBalance>> ListForYearAsync(int year, IReadOnlyCollection<long> leaveTypeIds, CancellationToken cancellationToken);

    /// <summary>
    /// The balances whose employee, leave type and year are each among those given: a superset of the
    /// combinations the caller wants, which it filters further. Not tracked.
    /// </summary>
    Task<IReadOnlyList<LeaveBalance>> ListForAsync(
        IReadOnlyCollection<long> employeeIds,
        IReadOnlyCollection<long> leaveTypeIds,
        IReadOnlyCollection<int> years,
        CancellationToken cancellationToken);

    void Add(LeaveBalance balance);

    void AddRange(IEnumerable<LeaveBalance> balances);
}

/// <summary>
/// Leave applications (FR-6.3 to FR-6.7). Every lookup by PublicId takes the caller's scope (FR-8.3) and applies
/// it to the applicant, so an application of someone outside the scope reads as not found.
/// </summary>
public interface ILeaveApplicationRepository
{
    /// <summary>
    /// An application inside <paramref name="scope"/> with its employee, leave type, days (released ones
    /// included, by date) and approvals with their approvers. Tracked.
    /// </summary>
    Task<LeaveApplication?> FindAsync(Guid publicId, EmployeeScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// One page of the applications inside <paramref name="scope"/> that match, newest first date first, loaded as
    /// <see cref="FindAsync"/>. Not tracked. With <paramref name="inbox"/>, only those its approver can decide now,
    /// soonest first date first.
    /// </summary>
    Task<PagedResult<LeaveApplication>> ListAsync(
        ListLeaveApplicationsQuery query, EmployeeScope scope, LeaveInbox? inbox, CancellationToken cancellationToken);

    /// <summary>
    /// The earliest application of the employee that is pending, manager-approved or approved and whose range
    /// shares a date with <paramref name="from"/>…<paramref name="to"/>; null if none. Not tracked.
    /// </summary>
    Task<LeaveApplication?> FindOverlappingAsync(long employeeId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The employee by internal ID, active or not. Tracked.</summary>
    Task<Employee?> FindEmployeeAsync(long employeeId, CancellationToken cancellationToken);

    void Add(LeaveApplication application);
}
