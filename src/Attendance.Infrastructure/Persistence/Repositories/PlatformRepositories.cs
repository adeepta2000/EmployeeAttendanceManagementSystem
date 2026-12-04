using Attendance.Application.Auditing;
using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Notifications;
using Attendance.Application.Periods;
using Attendance.Application.Reporting.Exports;
using Attendance.Application.Settings;
using Attendance.Domain.Auditing;
using Attendance.Domain.Notifications;
using Attendance.Domain.Periods;
using Attendance.Domain.Reporting;
using Attendance.Domain.Settings;
using Attendance.Infrastructure.Persistence.Interceptors;
using Attendance.Shared.Paging;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence.Repositories;

internal sealed class AttendancePeriodRepository(AttendanceDbContext db) : IAttendancePeriodRepository
{
    public Task<AttendancePeriod?> FindAsync(int year, int month, CancellationToken cancellationToken) =>
        db.AttendancePeriods.SingleOrDefaultAsync(p => p.Year == year && p.Month == month, cancellationToken);

    public async Task<IReadOnlyList<AttendancePeriod>> ListAsync(int year, CancellationToken cancellationToken) =>
        await db.AttendancePeriods.AsNoTracking()
            .Where(p => p.Year == year)
            .OrderBy(p => p.Month)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<long, string>> FindUserNamesAsync(IReadOnlyCollection<long> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<long, string>();
        }

        var ids = userIds.ToArray();
        var users = await db.Users.AsNoTracking()
            .Where(u => EF.Parameter(ids).Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.Email,
                Name = u.Employee == null ? null : u.Employee.FirstName + " " + u.Employee.LastName,
            })
            .ToListAsync(cancellationToken);

        return users.ToDictionary(u => u.Id, u => u.Name ?? u.Email);
    }

    public void Add(AttendancePeriod period) => db.AttendancePeriods.Add(period);
}

internal sealed class AuditLogRepository(AttendanceDbContext db) : IAuditLogRepository
{
    public void Add(AuditLog entry) => db.AuditLogs.Add(entry);

    public Task<string?> FindUserNameAsync(long userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (string?)u.Email).SingleOrDefaultAsync(cancellationToken);
}

internal sealed class AuditLogReader(AttendanceDbContext db) : IAuditLogReader
{
    // Each filter has an index to lead with: (EntityName, EntityId, TimestampUtc), (UserId, TimestampUtc), (TimestampUtc).
    public async Task<PagedResult<AuditLog>> ListAsync(AuditLogFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        var entries = db.AuditLogs.AsNoTracking();
        if (filter.EntityName is { } entityName)
        {
            entries = entries.Where(a => a.EntityName == entityName);
        }

        if (filter.EntityId is { } entityId)
        {
            entries = entries.Where(a => a.EntityId == entityId);
        }

        if (filter.UserId is { } userId)
        {
            entries = entries.Where(a => a.UserId == userId);
        }

        if (filter.Action is { } action)
        {
            entries = entries.Where(a => a.Action == action);
        }

        if (filter.FromUtc is { } from)
        {
            entries = entries.Where(a => a.TimestampUtc >= from);
        }

        if (filter.ToUtc is { } to)
        {
            entries = entries.Where(a => a.TimestampUtc <= to);
        }

        var total = await entries.CountAsync(cancellationToken);
        var items = await entries
            .OrderByDescending(a => a.TimestampUtc)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<AuditLog>(items, page, pageSize, total);
    }
}

internal sealed class NotificationRepository(AttendanceDbContext db, ICurrentUser currentUser) : INotificationRepository
{
    public void Add(Notification notification) => db.Notifications.Add(notification);

    public async Task<PagedResult<Notification>> ListForUserAsync(
        long userId, bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken)
    {
        var notifications = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (unreadOnly)
        {
            notifications = notifications.Where(n => !n.IsRead);
        }

        var total = await notifications.CountAsync(cancellationToken);
        var items = await notifications
            .OrderByDescending(n => n.CreatedAtUtc)
            .ThenByDescending(n => n.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<Notification>(items, page, pageSize, total);
    }

    public Task<int> CountUnreadAsync(long userId, CancellationToken cancellationToken) =>
        db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);

    public Task<Notification?> FindForUserAsync(Guid publicId, long userId, CancellationToken cancellationToken) =>
        db.Notifications.SingleOrDefaultAsync(n => n.PublicId == publicId && n.UserId == userId, cancellationToken);

    // Set-based, so the interceptor doesn't see it: the audit columns are stamped here, with its actor rule.
    // Notifications aren't audited (AuditPolicy), so nothing else is missed.
    public Task<int> MarkAllReadAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var actor = currentUser.UserId ?? AuditableEntityInterceptor.SystemActor;
        return db.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAtUtc, nowUtc)
                    .SetProperty(n => n.UpdatedAt, nowUtc)
                    .SetProperty(n => n.UpdatedBy, actor),
                cancellationToken);
    }
}

internal sealed class ReportExportRepository(AttendanceDbContext db) : IReportExportRepository
{
    public void Add(ReportExport export) => db.ReportExports.Add(export);

    public Task<ReportExport?> FindAsync(long id, CancellationToken cancellationToken) =>
        db.ReportExports.SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

    public Task<ReportExport?> FindForUserAsync(Guid publicId, long userId, CancellationToken cancellationToken) =>
        db.ReportExports.AsNoTracking().SingleOrDefaultAsync(e => e.PublicId == publicId && e.RequestedByUserId == userId, cancellationToken);

    public async Task<PagedResult<ReportExport>> ListForUserAsync(long userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var exports = db.ReportExports.AsNoTracking().Where(e => e.RequestedByUserId == userId);
        var total = await exports.CountAsync(cancellationToken);
        var items = await exports
            .OrderByDescending(e => e.RequestedAtUtc)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<ReportExport>(items, page, pageSize, total);
    }
}

internal sealed class AppSettingRepository(AttendanceDbContext db) : IAppSettingRepository
{
    public async Task<IReadOnlyList<AppSetting>> ListAsync(CancellationToken cancellationToken) =>
        await db.AppSettings.ToListAsync(cancellationToken);

    public void Add(AppSetting setting) => db.AppSettings.Add(setting);
}
