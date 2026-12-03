using Attendance.Application.Notifications.Outbox;
using Attendance.Domain.Identity;
using Attendance.Domain.Leave;
using Attendance.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class NotificationOutboxStore(AttendanceDbContext db) : INotificationOutboxStore
{
    // Both queues read their filtered indexes (IX_OutboxMessages_Queue, IX_Notifications_EmailQueue).
    public async Task<IReadOnlyList<OutboxMessage>> ListDueMessagesAsync(DateTime nowUtc, int take, CancellationToken cancellationToken) =>
        await db.OutboxMessages
            .Where(m => m.Status == OutboxMessageStatus.Pending && m.NextAttemptAtUtc <= nowUtc)
            .OrderBy(m => m.NextAttemptAtUtc)
            .ThenBy(m => m.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> FindMessagesAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        var keys = ids.ToArray();
        return await db.OutboxMessages.Where(m => EF.Parameter(keys).Contains(m.Id)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PendingNotificationEmail>> ListDueEmailsAsync(DateTime nowUtc, int take, CancellationToken cancellationToken)
    {
        var rows = await db.Notifications
            .Where(n => n.EmailStatus == NotificationEmailStatus.Pending && n.EmailNextAttemptAtUtc <= nowUtc)
            .OrderBy(n => n.EmailNextAttemptAtUtc)
            .ThenBy(n => n.Id)
            .Take(take)
            .Select(n => new { Notification = n, n.User.PublicId, n.User.Email, n.User.IsActive })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(r => new PendingNotificationEmail(r.Notification, r.PublicId, r.Email, r.IsActive))];
    }

    public void Add(Notification notification) => db.Notifications.Add(notification);
}

internal sealed class NotificationDirectory(AttendanceDbContext db) : INotificationDirectory
{
    public async Task<IReadOnlyList<LeaveNotice>> FindLeaveApplicationsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var keys = ids.ToArray();
        return await db.LeaveApplications.AsNoTracking()
            .IgnoreQueryFilters()
            .Where(a => EF.Parameter(keys).Contains(a.PublicId))
            .Select(a => new LeaveNotice(
                a.PublicId,
                a.EmployeeId,
                a.Employee.FirstName + " " + a.Employee.LastName,
                a.LeaveType.Name,
                a.FromDate,
                a.ToDate,
                a.TotalDays,
                a.Status,
                a.Approvals
                    .Where(x => x.ApprovalLevel == LeaveApprovalLevel.Manager && x.Status == LeaveApprovalDecision.Approved)
                    .Select(x => (long?)x.ApproverId)
                    .FirstOrDefault(),
                a.Approvals.OrderByDescending(x => x.ActionedAtUtc).Select(x => x.Comment).FirstOrDefault()))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RegularizationNotice>> FindRegularizationsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var keys = ids.ToArray();
        return await db.AttendanceRegularizations.AsNoTracking()
            .Where(r => EF.Parameter(keys).Contains(r.PublicId))
            .Select(r => new RegularizationNotice(
                r.PublicId, r.EmployeeId, r.Employee.FirstName + " " + r.Employee.LastName, r.AttendanceDate, r.Status))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OvertimeNotice>> FindOvertimeRecordsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var keys = ids.ToArray();
        return await db.OvertimeRecords.AsNoTracking()
            .IgnoreQueryFilters()
            .Where(r => EF.Parameter(keys).Contains(r.PublicId))
            .Select(r => new OvertimeNotice(
                r.PublicId, r.EmployeeId, r.Employee.FirstName + " " + r.Employee.LastName, r.AttendanceDate, r.Status, r.IsDeleted))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProcessingRunNotice>> FindProcessingRunsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var keys = ids.ToArray();
        return await db.ProcessingRuns.AsNoTracking()
            .Where(r => EF.Parameter(keys).Contains(r.PublicId))
            .Select(r => new ProcessingRunNotice(
                r.PublicId,
                r.RequestedByUserId,
                r.RequestedByUser.UserRoles.Any(ur => ur.Role.RolePermissions.Any(rp => rp.Permission.Code == Permissions.Scope.Company)),
                r.FromDate,
                r.ToDate,
                r.Scope,
                r.Status,
                r.DaysDone,
                r.Anomalies))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> FindApproversAsync(
        IReadOnlyCollection<long> employeeIds, string permission, CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return new Dictionary<long, IReadOnlyList<long>>();
        }

        var ids = employeeIds.ToArray();

        // Each employee's own login (never told to decide their own request) and their active manager's login, when
        // that login is active and may decide.
        var employees = await db.Employees.AsNoTracking()
            .Where(e => EF.Parameter(ids).Contains(e.Id))
            .Select(e => new
            {
                e.Id,
                OwnUser = db.Users.Where(u => u.EmployeeId == e.Id).Select(u => (long?)u.Id).FirstOrDefault(),
                ManagerUser = e.ReportingManager != null && e.ReportingManager.IsActive
                    ? db.Users
                        .Where(u => u.EmployeeId == e.ReportingManagerId && u.IsActive
                            && u.UserRoles.Any(ur => ur.Role.RolePermissions.Any(rp => rp.Permission.Code == permission)))
                        .Select(u => (long?)u.Id)
                        .FirstOrDefault()
                    : null,
            })
            .ToListAsync(cancellationToken);

        // HR picks up whoever has no manager who can decide (the inboxes' rule), loaded once if anyone needs it.
        IReadOnlyList<long> hr = employees.Any(e => e.ManagerUser is null)
            ? await FindUsersWithPermissionsAsync([permission, Permissions.Scope.Company], cancellationToken)
            : [];

        return employees.ToDictionary(
            e => e.Id,
            e => (IReadOnlyList<long>)(e.ManagerUser is { } manager ? [manager] : [.. hr.Where(userId => userId != e.OwnUser)]));
    }

    public async Task<IReadOnlyList<long>> FindUsersWithPermissionsAsync(IReadOnlyCollection<string> permissions, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking().Where(u => u.IsActive);
        foreach (var code in permissions)
        {
            users = users.Where(u => u.UserRoles.Any(ur => ur.Role.RolePermissions.Any(rp => rp.Permission.Code == code)));
        }

        return await users.OrderBy(u => u.Id).Select(u => u.Id).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, long>> FindUsersOfEmployeesAsync(IReadOnlyCollection<long> employeeIds, CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return new Dictionary<long, long>();
        }

        var ids = employeeIds.ToArray();
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.EmployeeId != null && EF.Parameter(ids).Contains(u.EmployeeId.Value))
            .Select(u => new { EmployeeId = u.EmployeeId!.Value, u.Id })
            .ToListAsync(cancellationToken);
        return users.GroupBy(u => u.EmployeeId).ToDictionary(g => g.Key, g => g.First().Id);
    }
}
