using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Files;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Leave.Abstractions;
using Attendance.Application.Organization.Abstractions;
using Attendance.Domain.Identity;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Shared.Results;
using Microsoft.Extensions.Logging;

namespace Attendance.Application.Leave.Applications;

// Every handler that moves days on a balance saves the application and the balance in one transaction, and
// retries when a concurrent request changed the same balance (its PendingDays/TakenDays are concurrency
// tokens) or took the same day (unique live day per employee and date). The retry reads everything again, so
// it ends in the right answer: success, or the precise refusal (insufficient balance, overlap, already decided).

internal sealed class SubmitLeaveApplicationCommandHandler(
    ILeaveApplicationRepository applications,
    ILeaveBalanceRepository balances,
    IMasterDataRepository<LeaveType> leaveTypes,
    LeaveApplicationPlanner planner,
    IUserContextService userContext,
    IFileStore files,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<SubmitLeaveApplicationCommandHandler> logger)
    : ICommandHandler<SubmitLeaveApplicationCommand, Result<LeaveApplicationDto>>
{
    private const string AttachmentCategory = "leave";

    public async Task<Result<LeaveApplicationDto>> HandleAsync(SubmitLeaveApplicationCommand command, CancellationToken cancellationToken)
    {
        var attachment = await ReadAttachmentAsync(command.Attachment, cancellationToken);
        if (!attachment.IsSuccess)
        {
            return attachment.Error;
        }

        var stored = new StoredAttachment();
        var submitted = false;
        try
        {
            var result = await LeaveConcurrency.RetryAsync(
                unitOfWork,
                logger,
                () => TrySubmitAsync(command, attachment.Value, stored, cancellationToken));
            submitted = result.IsSuccess;
            return result;
        }
        finally
        {
            if (!submitted && stored.Path is { } path)
            {
                await DeleteQuietlyAsync(path);
            }
        }
    }

    private async Task<Result<LeaveApplicationDto>> TrySubmitAsync(
        SubmitLeaveApplicationCommand command, PendingAttachment? attachment, StoredAttachment stored, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        var employee = current.EmployeeId is { } employeeId ? await applications.FindEmployeeAsync(employeeId, cancellationToken) : null;
        if (employee is not { IsActive: true })
        {
            return LeaveErrors.NoEmployeeRecord;
        }

        var leaveType = await leaveTypes.FindAsync(command.LeaveTypeId, cancellationToken);
        if (leaveType is null)
        {
            return LeaveErrors.LeaveTypeNotFound;
        }

        var plan = await planner.PlanAsync(
            employee, leaveType, command.FromDate, command.ToDate, command.IsHalfDayStart, command.IsHalfDayEnd,
            hasAttachment: attachment is not null, cancellationToken);
        if (!plan.CanSubmit)
        {
            return LeaveErrors.FromProblem(plan.Problems[0]);
        }

        // Stored once, on the first attempt that gets this far; a retry reuses it.
        if (attachment is not null && stored.Path is null)
        {
            stored.Path = await files.SaveAsync(AttachmentCategory, attachment.Content, attachment.Extension, cancellationToken);
        }

        var count = plan.Count!;
        var application = LeaveApplication.Submit(
            employee, leaveType, count, command.IsHalfDayStart, command.IsHalfDayEnd, command.Reason, stored.Path,
            timeProvider.GetUtcNow().UtcDateTime);

        // BR-13: reserve the days on each year's balance. Paid leave has a balance for every year (the plan
        // checked); unpaid leave without one gets one opened at zero, so its days are on record.
        foreach (var (year, days) in count.DaysByYear)
        {
            if (plan.Balances.GetValueOrDefault(year) is not { } balance)
            {
                balance = LeaveBalance.Open(employee.Id, leaveType, year, 0, 0, 0, 0);
                balances.Add(balance);
            }

            balance.Reserve(days, leaveType.IsPaid);
        }

        applications.Add(application);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return application.ToDto();
    }

    /// <summary>Reads the upload into memory (at most 5 MB) and checks that its content is what its extension says.</summary>
    private static async Task<Result<PendingAttachment?>> ReadAttachmentAsync(UploadedFile? upload, CancellationToken cancellationToken)
    {
        if (upload is null)
        {
            return Result<PendingAttachment?>.Success(null);
        }

        var extension = LeaveAttachmentRules.FindExtension(upload.FileName)!;
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await upload.Content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > LeaveAttachmentRules.MaxBytes)
            {
                return LeaveErrors.InvalidAttachment($"The attachment must be at most {LeaveAttachmentRules.MaxBytes / (1024 * 1024)} MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        var content = buffer.ToArray();
        if (content.Length == 0 || !LeaveAttachmentRules.HasSignature(extension, content))
        {
            return LeaveErrors.InvalidAttachment($"The attachment isn't a valid {extension.TrimStart('.').ToUpperInvariant()} file.");
        }

        return new PendingAttachment(content, extension);
    }

    private async Task DeleteQuietlyAsync(string path)
    {
        try
        {
            await files.DeleteAsync(path, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not remove the attachment of a leave application that wasn't submitted");
        }
    }

    private sealed record PendingAttachment(byte[] Content, string Extension);

    private sealed class StoredAttachment
    {
        public string? Path { get; set; }
    }
}

internal sealed class ApproveLeaveApplicationCommandHandler(
    LeaveDecisionService decisions,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<ApproveLeaveApplicationCommandHandler> logger)
    : ICommandHandler<ApproveLeaveApplicationCommand, Result<LeaveApplicationDto>>
{
    public Task<Result<LeaveApplicationDto>> HandleAsync(ApproveLeaveApplicationCommand command, CancellationToken cancellationToken) =>
        LeaveConcurrency.RetryAsync<Result<LeaveApplicationDto>>(unitOfWork, logger, async () =>
        {
            var found = await decisions.FindToDecideAsync(command.PublicId, approving: true, cancellationToken);
            if (!found.IsSuccess)
            {
                return found.Error;
            }

            var (application, approver, balances) = found.Value;
            if (application.Approve(approver, timeProvider.GetUtcNow().UtcDateTime, command.Comment))
            {
                foreach (var (year, days) in application.DaysByYear())
                {
                    balances[year].ConfirmReserved(days);
                }
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return application.ToDto();
        });
}

internal sealed class RejectLeaveApplicationCommandHandler(
    LeaveDecisionService decisions,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<RejectLeaveApplicationCommandHandler> logger)
    : ICommandHandler<RejectLeaveApplicationCommand, Result<LeaveApplicationDto>>
{
    public Task<Result<LeaveApplicationDto>> HandleAsync(RejectLeaveApplicationCommand command, CancellationToken cancellationToken) =>
        LeaveConcurrency.RetryAsync<Result<LeaveApplicationDto>>(unitOfWork, logger, async () =>
        {
            var found = await decisions.FindToDecideAsync(command.PublicId, approving: false, cancellationToken);
            if (!found.IsSuccess)
            {
                return found.Error;
            }

            var (application, approver, balances) = found.Value;
            application.Reject(approver, timeProvider.GetUtcNow().UtcDateTime, command.Comment);
            foreach (var (year, days) in application.DaysByYear())
            {
                balances[year].ReleaseReserved(days);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return application.ToDto();
        });
}

internal sealed class CancelLeaveApplicationCommandHandler(
    ILeaveApplicationRepository applications,
    ILeaveBalanceRepository balanceRepository,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<CancelLeaveApplicationCommandHandler> logger)
    : ICommandHandler<CancelLeaveApplicationCommand, Result<LeaveApplicationDto>>
{
    public Task<Result<LeaveApplicationDto>> HandleAsync(CancelLeaveApplicationCommand command, CancellationToken cancellationToken) =>
        LeaveConcurrency.RetryAsync<Result<LeaveApplicationDto>>(unitOfWork, logger, async () =>
        {
            var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
            var application = await applications.FindAsync(command.PublicId, scope, cancellationToken);
            if (application is null)
            {
                return LeaveErrors.NotFound;
            }

            var current = await userContext.GetCurrentAsync(cancellationToken);
            var isApplicant = current.EmployeeId is { } employeeId && application.IsAppliedBy(employeeId);
            if (!isApplicant && !current.HasPermission(Permissions.Leave.Approve))
            {
                return LeaveErrors.NotAllowedToCancel;
            }

            if (!application.HoldsReservation && application.Status != LeaveApplicationStatus.Approved)
            {
                return LeaveErrors.NotCancellable(application.Status);
            }

            // Approved leave is on attendance: cancelling it changes those dates, so it needs a reason and
            // an unlocked period (FR-10.1). Pending leave isn't on attendance yet.
            if (application.Status == LeaveApplicationStatus.Approved)
            {
                if (string.IsNullOrWhiteSpace(command.Reason))
                {
                    return LeaveErrors.CancelReasonRequired;
                }

                var locked = await periodLocks.FindLockedDatesAsync(application.FromDate, application.ToDate, cancellationToken);
                if (locked.Count > 0)
                {
                    return LeaveErrors.PeriodLocked(locked);
                }
            }

            var balances = await LeaveDecisionService.LoadBalancesAsync(balanceRepository, application, cancellationToken);
            var previous = application.Cancel(timeProvider.GetUtcNow().UtcDateTime, command.Reason);
            foreach (var (year, days) in application.DaysByYear())
            {
                if (previous == LeaveApplicationStatus.Approved)
                {
                    balances[year].RestoreTaken(days);
                }
                else
                {
                    balances[year].ReleaseReserved(days);
                }
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            return application.ToDto();
        });
}

/// <summary>Finds an application the caller may approve or reject now, with the checks of FR-6.5 and BR-09.</summary>
internal sealed class LeaveDecisionService(
    ILeaveApplicationRepository applications,
    ILeaveBalanceRepository balances,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks)
{
    /// <summary>
    /// The application, the caller as approver and the application's balances by year. NotFound outside the
    /// caller's scope; Forbidden for their own application (BR-09, checked before anything else about it), for
    /// the HR level without company scope, and for the manager who already approved it; Conflict once decided;
    /// approving into a locked period (FR-10.1) is refused too.
    /// </summary>
    public async Task<Result<(LeaveApplication Application, Employee Approver, IReadOnlyDictionary<int, LeaveBalance> Balances)>> FindToDecideAsync(
        Guid publicId, bool approving, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var application = await applications.FindAsync(publicId, scope, cancellationToken);
        if (application is null)
        {
            return LeaveErrors.NotFound;
        }

        var current = await userContext.GetCurrentAsync(cancellationToken);
        var approver = current.EmployeeId is { } employeeId ? await applications.FindEmployeeAsync(employeeId, cancellationToken) : null;
        if (approver is null)
        {
            return LeaveErrors.NoEmployeeRecord;
        }

        // BR-09 first, so holding leave.approve, the Manager role or company-wide scope never lets anyone
        // decide their own application.
        if (application.IsAppliedBy(approver.Id))
        {
            return LeaveErrors.SelfApproval;
        }

        if (application.AwaitingLevel is not { } level)
        {
            return LeaveErrors.NotAwaitingDecision(application.Status);
        }

        if (level == LeaveApprovalLevel.Hr)
        {
            if (!current.HasPermission(Permissions.Scope.Company))
            {
                return LeaveErrors.HrApprovalRequired;
            }

            if (application.Approvals.Any(a => a.ApproverId == approver.Id))
            {
                return LeaveErrors.SameApprover;
            }
        }

        if (approving)
        {
            var locked = await periodLocks.FindLockedDatesAsync(application.FromDate, application.ToDate, cancellationToken);
            if (locked.Count > 0)
            {
                return LeaveErrors.PeriodLocked(locked);
            }
        }

        return (application, approver, await LoadBalancesAsync(balances, application, cancellationToken));
    }

    /// <summary>The balances the application's days are reserved or taken on, by year. Every one must exist.</summary>
    public static async Task<IReadOnlyDictionary<int, LeaveBalance>> LoadBalancesAsync(
        ILeaveBalanceRepository balances, LeaveApplication application, CancellationToken cancellationToken)
    {
        var years = application.DaysByYear().Keys.ToArray();
        var found = (await balances.FindAsync(application.EmployeeId, application.LeaveTypeId, years, cancellationToken))
            .ToDictionary(b => b.Year);
        if (found.Count != years.Length)
        {
            throw new InvalidOperationException($"Leave application {application.PublicId} has days in a year without a balance.");
        }

        return found;
    }
}

internal static class LeaveConcurrency
{
    public const int MaxAttempts = 3;

    /// <summary>
    /// Runs <paramref name="attempt"/>, and again from a clean change tracker when its save lost a race with a
    /// concurrent request on the same balance or day. The last attempt's conflict surfaces as a 409.
    /// </summary>
    public static async Task<T> RetryAsync<T>(IUnitOfWork unitOfWork, ILogger logger, Func<Task<T>> attempt)
    {
        for (var number = 1; ; number++)
        {
            try
            {
                return await attempt();
            }
            catch (Exception exception) when (exception is ConcurrencyConflictException or DuplicateKeyException && number < MaxAttempts)
            {
                logger.LogInformation("A leave change clashed with a concurrent one (attempt {Attempt}); checking again", number);
                unitOfWork.DiscardChanges();
            }
        }
    }
}
