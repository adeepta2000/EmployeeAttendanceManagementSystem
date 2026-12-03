using System.Globalization;
using Attendance.Domain.Capture;
using Attendance.Domain.Identity;
using Attendance.Domain.Leave;
using Attendance.Domain.Notifications;
using Attendance.Domain.Overtime;
using Attendance.Domain.Processing;

namespace Attendance.Application.Notifications.Outbox;

public sealed record LeaveNotice(
    Guid ApplicationId,
    long EmployeeId,
    string EmployeeName,
    string LeaveTypeName,
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalDays,
    LeaveApplicationStatus Status,
    long? ManagerApproverEmployeeId,
    string? LastComment);

public sealed record RegularizationNotice(Guid RegularizationId, long EmployeeId, string EmployeeName, DateOnly AttendanceDate, RegularizationStatus Status);

public sealed record OvertimeNotice(Guid RecordId, long EmployeeId, string EmployeeName, DateOnly AttendanceDate, OvertimeRecordStatus Status, bool IsDeleted);

/// <param name="RequesterHasCompanyScope">The requester holds <c>scope.company</c>, so "everyone" meant the whole company.</param>
public sealed record ProcessingRunNotice(
    Guid RunId,
    long RequestedByUserId,
    bool RequesterHasCompanyScope,
    DateOnly FromDate,
    DateOnly ToDate,
    ProcessingRunScope Scope,
    ProcessingRunStatus Status,
    int Days,
    int Anomalies);

/// <summary>The reads the composers need: what an event is about and who should hear of it.</summary>
public interface INotificationDirectory
{
    Task<IReadOnlyList<LeaveNotice>> FindLeaveApplicationsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<RegularizationNotice>> FindRegularizationsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<OvertimeNotice>> FindOvertimeRecordsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProcessingRunNotice>> FindProcessingRunsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Per employee, the active users who decide their requests at the first level (the inboxes' rule): the active
    /// reporting manager's active login when it holds <paramref name="permission"/>, otherwise every active user with
    /// <paramref name="permission"/> and <c>scope.company</c>. Never the employee's own login (BR-09).
    /// </summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> FindApproversAsync(
        IReadOnlyCollection<long> employeeIds, string permission, CancellationToken cancellationToken);

    /// <summary>Active users holding every one of the permissions.</summary>
    Task<IReadOnlyList<long>> FindUsersWithPermissionsAsync(IReadOnlyCollection<string> permissions, CancellationToken cancellationToken);

    /// <summary>The active login of each employee that has one.</summary>
    Task<IReadOnlyDictionary<long, long>> FindUsersOfEmployeesAsync(IReadOnlyCollection<long> employeeIds, CancellationToken cancellationToken);
}

/// <summary>Links and wording shared by the composers. Links are client paths (never absolute: see <see cref="Notification"/>).</summary>
internal static class NotificationText
{
    public static string Range(DateOnly from, DateOnly to) => from == to
        ? from.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
        : from.Year == to.Year
            ? $"{from.ToString("d MMM", CultureInfo.InvariantCulture)} – {to.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}"
            : $"{from.ToString("d MMM yyyy", CultureInfo.InvariantCulture)} – {to.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";

    public static string Days(decimal days) =>
        days == 1 ? "1 day" : $"{days.ToString("0.#", CultureInfo.InvariantCulture)} days";

    public static string Inbox(string tab, Guid? selected = null) =>
        selected is { } id ? $"/approvals?tab={tab}&selected={id}" : $"/approvals?tab={tab}";
}

/// <summary>FR-11.2 "leave submitted": the first-level approvers hear of it.</summary>
internal sealed class LeaveSubmittedComposer(INotificationDirectory directory) : NotificationComposer<LeaveApplicationSubmitted>
{
    protected override async Task<IReadOnlyList<NotificationDraft>> ComposeAsync(
        IReadOnlyList<LeaveApplicationSubmitted> events, CancellationToken cancellationToken)
    {
        // Withdrawn or already decided before the reader got to it: nothing waits any more.
        var notices = (await directory.FindLeaveApplicationsAsync([.. events.Select(e => e.ApplicationId)], cancellationToken))
            .Where(n => n.Status == LeaveApplicationStatus.Pending)
            .ToList();
        var approvers = await directory.FindApproversAsync([.. notices.Select(n => n.EmployeeId).Distinct()], Permissions.Leave.Approve, cancellationToken);

        return [.. notices.SelectMany(n => approvers.GetValueOrDefault(n.EmployeeId, []).Select(userId => new NotificationDraft(
            userId,
            NotificationType.LeaveSubmitted,
            $"Leave request from {n.EmployeeName}",
            $"{n.EmployeeName} applied for {n.LeaveTypeName}, {NotificationText.Range(n.FromDate, n.ToDate)} ({NotificationText.Days(n.TotalDays)}). It waits for your decision.",
            NotificationText.Inbox("leave", n.ApplicationId),
            SendEmail: true)))];
    }
}

/// <summary>
/// FR-11.2 "leave approved / rejected": the applicant hears the decision. After a manager's approval of leave that
/// also needs HR, HR's approvers are asked for theirs (never the manager who just approved, nor the applicant).
/// </summary>
internal sealed class LeaveDecidedComposer(INotificationDirectory directory) : NotificationComposer<LeaveApplicationDecided>
{
    protected override async Task<IReadOnlyList<NotificationDraft>> ComposeAsync(
        IReadOnlyList<LeaveApplicationDecided> events, CancellationToken cancellationToken)
    {
        var notices = (await directory.FindLeaveApplicationsAsync([.. events.Select(e => e.ApplicationId)], cancellationToken))
            .ToDictionary(n => n.ApplicationId);
        var employeeIds = notices.Values.SelectMany(n => new[] { n.EmployeeId, n.ManagerApproverEmployeeId ?? 0 }).Where(id => id > 0).Distinct().ToList();
        var logins = await directory.FindUsersOfEmployeesAsync(employeeIds, cancellationToken);
        IReadOnlyList<long> hr = events.Any(e => e.Status == LeaveApplicationStatus.ManagerApproved)
            ? await directory.FindUsersWithPermissionsAsync([Permissions.Leave.Approve, Permissions.Scope.Company], cancellationToken)
            : [];

        var drafts = new List<NotificationDraft>();
        foreach (var decided in events)
        {
            if (!notices.TryGetValue(decided.ApplicationId, out var n))
            {
                continue;
            }

            var what = $"{n.LeaveTypeName}, {NotificationText.Range(n.FromDate, n.ToDate)} ({NotificationText.Days(n.TotalDays)})";
            var applicant = logins.TryGetValue(n.EmployeeId, out var applicantUser) ? applicantUser : (long?)null;
            switch (decided.Status)
            {
                case LeaveApplicationStatus.Approved when applicant is { } user:
                    drafts.Add(new NotificationDraft(
                        user, NotificationType.LeaveApproved, "Your leave is approved", $"{what} is approved.", "/leave/me", SendEmail: true));
                    break;

                case LeaveApplicationStatus.Rejected when applicant is { } user:
                    var reason = string.IsNullOrWhiteSpace(n.LastComment) ? string.Empty : $" Reason: {n.LastComment}";
                    drafts.Add(new NotificationDraft(
                        user, NotificationType.LeaveRejected, "Your leave was not approved", $"{what} was not approved.{reason}", "/leave/me", SendEmail: true));
                    break;

                case LeaveApplicationStatus.ManagerApproved:
                    if (applicant is { } applicantId)
                    {
                        drafts.Add(new NotificationDraft(
                            applicantId,
                            NotificationType.LeaveApproved,
                            "Your manager approved your leave",
                            $"{what} is approved by your manager and now waits for HR.",
                            "/leave/me",
                            SendEmail: false));
                    }

                    var manager = n.ManagerApproverEmployeeId is { } m && logins.TryGetValue(m, out var managerUser) ? managerUser : (long?)null;
                    drafts.AddRange(hr
                        .Where(userId => userId != applicant && userId != manager)
                        .Select(userId => new NotificationDraft(
                            userId,
                            NotificationType.LeaveSubmitted,
                            $"Leave request from {n.EmployeeName} needs HR approval",
                            $"{n.EmployeeName}'s {what} is approved by their manager and waits for HR's decision.",
                            NotificationText.Inbox("leave", n.ApplicationId),
                            SendEmail: true)));
                    break;
            }
        }

        return drafts;
    }
}

/// <summary>FR-11.2 "regularization raised": the first-level approvers hear of it.</summary>
internal sealed class RegularizationRaisedComposer(INotificationDirectory directory) : NotificationComposer<RegularizationRaised>
{
    protected override async Task<IReadOnlyList<NotificationDraft>> ComposeAsync(
        IReadOnlyList<RegularizationRaised> events, CancellationToken cancellationToken)
    {
        var notices = (await directory.FindRegularizationsAsync([.. events.Select(e => e.RegularizationId)], cancellationToken))
            .Where(n => n.Status == RegularizationStatus.Pending)
            .ToList();
        var approvers = await directory.FindApproversAsync(
            [.. notices.Select(n => n.EmployeeId).Distinct()], Permissions.Regularization.Approve, cancellationToken);

        return [.. notices.SelectMany(n => approvers.GetValueOrDefault(n.EmployeeId, []).Select(userId => new NotificationDraft(
            userId,
            NotificationType.RegularizationRaised,
            $"Attendance correction from {n.EmployeeName}",
            $"{n.EmployeeName} asked to correct their attendance on {NotificationText.Range(n.AttendanceDate, n.AttendanceDate)}. It waits for your decision.",
            NotificationText.Inbox("regularization", n.RegularizationId),
            SendEmail: true)))];
    }
}

/// <summary>
/// FR-11.2 "OT pending approval", as one digest per approver per reader run: processing writes OT for a whole team at
/// once, and a notification per day would bury the inbox.
/// </summary>
internal sealed class OvertimeAwaitingApprovalComposer(INotificationDirectory directory) : NotificationComposer<OvertimeAwaitingApproval>
{
    private const int NamesShown = 4;

    protected override async Task<IReadOnlyList<NotificationDraft>> ComposeAsync(
        IReadOnlyList<OvertimeAwaitingApproval> events, CancellationToken cancellationToken)
    {
        // Decided, removed or reset again since: only what still waits counts.
        var notices = (await directory.FindOvertimeRecordsAsync([.. events.Select(e => e.RecordId).Distinct()], cancellationToken))
            .Where(n => !n.IsDeleted && n.Status == OvertimeRecordStatus.Pending)
            .ToList();
        var approvers = await directory.FindApproversAsync(
            [.. notices.Select(n => n.EmployeeId).Distinct()], Permissions.Overtime.Approve, cancellationToken);

        return [.. notices
            .SelectMany(n => approvers.GetValueOrDefault(n.EmployeeId, []).Select(userId => (UserId: userId, Notice: n)))
            .GroupBy(x => x.UserId, x => x.Notice)
            .Select(group =>
            {
                var days = group.Count();
                var people = group.GroupBy(n => n.EmployeeName).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
                var named = string.Join(", ", people.Take(NamesShown).Select(p => $"{p.Key} ({(p.Count() == 1 ? "1 day" : $"{p.Count()} days")})"));
                var more = people.Count > NamesShown ? $" and {people.Count - NamesShown} more" : string.Empty;
                return new NotificationDraft(
                    group.Key,
                    NotificationType.OvertimePendingApproval,
                    days == 1 ? "1 overtime day waits for your approval" : $"{days} overtime days wait for your approval",
                    $"{named}{more}.",
                    NotificationText.Inbox("overtime"),
                    SendEmail: true);
            })];
    }
}

/// <summary>
/// FR-11.2 "monthly processing complete": whoever started a manual run hears how it ended; when a successful run
/// covered whole calendar months for everyone, the people who lock periods hear that the month is ready to review.
/// </summary>
internal sealed class ProcessingRunFinishedComposer(INotificationDirectory directory) : NotificationComposer<ProcessingRunFinished>
{
    protected override async Task<IReadOnlyList<NotificationDraft>> ComposeAsync(
        IReadOnlyList<ProcessingRunFinished> events, CancellationToken cancellationToken)
    {
        // A failed run that Hangfire is retrying is running again: say nothing until it ends for good.
        var runs = (await directory.FindProcessingRunsAsync([.. events.Select(e => e.RunId).Distinct()], cancellationToken))
            .Where(r => r.Status is ProcessingRunStatus.Succeeded or ProcessingRunStatus.Failed)
            .ToList();
        IReadOnlyList<long> lockers = runs.Any(r => WholeMonths(r).Count > 0)
            ? await directory.FindUsersWithPermissionsAsync([Permissions.Period.Lock], cancellationToken)
            : [];

        var drafts = new List<NotificationDraft>();
        foreach (var run in runs)
        {
            var range = NotificationText.Range(run.FromDate, run.ToDate);
            var link = $"/attendance/processing?run={run.RunId}";
            drafts.Add(run.Status == ProcessingRunStatus.Succeeded
                ? new NotificationDraft(
                    run.RequestedByUserId,
                    NotificationType.ProcessingCompleted,
                    "Attendance processing finished",
                    $"{range}: {run.Days} employee-days processed, {run.Anomalies} with anomalies to review.",
                    link,
                    SendEmail: false)
                : new NotificationDraft(
                    run.RequestedByUserId,
                    NotificationType.ProcessingFailed,
                    "Attendance processing failed",
                    $"Processing {range} didn't finish. Run it again; if it fails again, ask IT to check the job log.",
                    link,
                    SendEmail: false));

            foreach (var month in WholeMonths(run))
            {
                var name = month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
                drafts.AddRange(lockers.Where(userId => userId != run.RequestedByUserId).Select(userId => new NotificationDraft(
                    userId,
                    NotificationType.ProcessingCompleted,
                    $"{name} is processed",
                    $"Attendance for {name} is processed for everyone. Review the anomalies, then lock the month.",
                    $"/attendance/periods?year={month.Year}",
                    SendEmail: false)));
            }
        }

        return drafts;
    }

    /// <summary>The calendar months a successful company-wide run covered completely.</summary>
    private static List<DateOnly> WholeMonths(ProcessingRunNotice run)
    {
        if (run.Status != ProcessingRunStatus.Succeeded || run.Scope != ProcessingRunScope.Everyone || !run.RequesterHasCompanyScope)
        {
            return [];
        }

        var months = new List<DateOnly>();
        for (var month = new DateOnly(run.FromDate.Year, run.FromDate.Month, 1); month.AddMonths(1).AddDays(-1) <= run.ToDate; month = month.AddMonths(1))
        {
            if (month >= run.FromDate)
            {
                months.Add(month);
            }
        }

        return months;
    }
}
