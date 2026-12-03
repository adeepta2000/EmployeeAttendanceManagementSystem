using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Periods;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Organization;
using Attendance.Shared.Results;

namespace Attendance.Application.Capture.Regularizations;

// The requester raises, changes and cancels their own request; someone with regularization.approve and
// the requester in their scope (FR-8.3) decides it, never the requester themselves (BR-09). Approving
// raises AttendanceRecalculationRequested, which the unit of work dispatches once the decision is saved.
// A request for a date in a locked month can't be raised, changed or decided (FR-10.1); withdrawing a pending
// one still works, since it was never on attendance.

internal sealed class RaiseRegularizationCommandHandler(
    IRegularizationRepository regularizations,
    IUserContextService userContext,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<RaiseRegularizationCommand, Result<RegularizationDto>>
{
    public async Task<Result<RegularizationDto>> HandleAsync(RaiseRegularizationCommand command, CancellationToken cancellationToken)
    {
        var requester = await userContext.FindCallerEmployeeAsync(regularizations, cancellationToken);
        if (requester is not { IsActive: true })
        {
            return RegularizationErrors.NoEmployeeRecord;
        }

        if (command.AttendanceDate < requester.JoiningDate)
        {
            return RegularizationErrors.BeforeJoining;
        }

        var nowLocal = BusinessTime.ToLocal(timeProvider.GetUtcNow().UtcDateTime);
        if (RegularizationTimes.FindProblem(command.AttendanceDate, command.RequestedInLocal, command.RequestedOutLocal, nowLocal) is { } problem)
        {
            return RegularizationErrors.InvalidTimes(problem);
        }

        if (await periodLocks.CheckUnlockedAsync(command.AttendanceDate, RegularizationAccess.RegularizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        if (await regularizations.PendingExistsAsync(requester.Id, command.AttendanceDate, exceptId: null, cancellationToken))
        {
            return RegularizationErrors.PendingExists(command.AttendanceDate);
        }

        var regularization = AttendanceRegularization.Raise(
            requester, command.AttendanceDate, command.RequestedInLocal, command.RequestedOutLocal, command.Reason, nowLocal);
        regularizations.Add(regularization);

        // The filtered unique index catches a concurrent duplicate; it surfaces as a 409 like the check above.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return regularization.ToDto();
    }
}

internal sealed class UpdateRegularizationCommandHandler(
    IRegularizationRepository regularizations,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<UpdateRegularizationCommand, Result<RegularizationDto>>
{
    public async Task<Result<RegularizationDto>> HandleAsync(UpdateRegularizationCommand command, CancellationToken cancellationToken)
    {
        var found = await RegularizationAccess.FindOwnAsync(command.PublicId, regularizations, userContext, scopes, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var regularization = found.Value;
        if (await periodLocks.CheckUnlockedAsync(regularization.AttendanceDate, RegularizationAccess.RegularizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        var nowLocal = BusinessTime.ToLocal(timeProvider.GetUtcNow().UtcDateTime);
        if (RegularizationTimes.FindProblem(regularization.AttendanceDate, command.RequestedInLocal, command.RequestedOutLocal, nowLocal) is { } problem)
        {
            return RegularizationErrors.InvalidTimes(problem);
        }

        regularization.Update(command.RequestedInLocal, command.RequestedOutLocal, command.Reason, nowLocal);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return regularization.ToDto();
    }
}

internal sealed class CancelRegularizationCommandHandler(
    IRegularizationRepository regularizations,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IUnitOfWork unitOfWork)
    : ICommandHandler<CancelRegularizationCommand, Result<RegularizationDto>>
{
    public async Task<Result<RegularizationDto>> HandleAsync(CancelRegularizationCommand command, CancellationToken cancellationToken)
    {
        var found = await RegularizationAccess.FindOwnAsync(command.PublicId, regularizations, userContext, scopes, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        found.Value.Cancel();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return found.Value.ToDto();
    }
}

internal sealed class ApproveRegularizationCommandHandler(
    IRegularizationRepository regularizations,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<ApproveRegularizationCommand, Result<RegularizationDto>>
{
    public async Task<Result<RegularizationDto>> HandleAsync(ApproveRegularizationCommand command, CancellationToken cancellationToken)
    {
        var found = await RegularizationAccess.FindToDecideAsync(command.PublicId, regularizations, userContext, scopes, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (regularization, approver) = found.Value;
        if (await periodLocks.CheckUnlockedAsync(regularization.AttendanceDate, RegularizationAccess.RegularizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        regularization.Approve(approver, timeProvider.GetUtcNow().UtcDateTime, command.Comment);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return regularization.ToDto();
    }
}

internal sealed class RejectRegularizationCommandHandler(
    IRegularizationRepository regularizations,
    IUserContextService userContext,
    EmployeeScopeResolver scopes,
    IAttendancePeriodLocks periodLocks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
    : ICommandHandler<RejectRegularizationCommand, Result<RegularizationDto>>
{
    public async Task<Result<RegularizationDto>> HandleAsync(RejectRegularizationCommand command, CancellationToken cancellationToken)
    {
        var found = await RegularizationAccess.FindToDecideAsync(command.PublicId, regularizations, userContext, scopes, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (regularization, approver) = found.Value;
        if (await periodLocks.CheckUnlockedAsync(regularization.AttendanceDate, RegularizationAccess.RegularizationSubject, cancellationToken) is { } locked)
        {
            return locked;
        }

        regularization.Reject(approver, timeProvider.GetUtcNow().UtcDateTime, command.Comment);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return regularization.ToDto();
    }
}

internal static class RegularizationAccess
{
    /// <summary>For the period-lock refusal (FR-10.1).</summary>
    public const string RegularizationSubject = "a regularization";

    /// <summary>The caller's own employee record, or null for an account without one.</summary>
    public static async Task<Employee?> FindCallerEmployeeAsync(
        this IUserContextService userContext, IRegularizationRepository regularizations, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        return current.EmployeeId is { } employeeId
            ? await regularizations.FindEmployeeAsync(employeeId, cancellationToken)
            : null;
    }

    /// <summary>A pending request the caller raised: NotFound outside their scope, Forbidden if someone else's.</summary>
    public static async Task<Result<AttendanceRegularization>> FindOwnAsync(
        Guid publicId,
        IRegularizationRepository regularizations,
        IUserContextService userContext,
        EmployeeScopeResolver scopes,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var regularization = await regularizations.FindAsync(publicId, scope, cancellationToken);
        if (regularization is null)
        {
            return RegularizationErrors.NotFound;
        }

        var current = await userContext.GetCurrentAsync(cancellationToken);
        if (current.EmployeeId is not { } employeeId || !regularization.IsRequestedBy(employeeId))
        {
            return RegularizationErrors.NotRequester;
        }

        return regularization.IsPending ? regularization : RegularizationErrors.NotPending(regularization.Status);
    }

    /// <summary>
    /// A pending request the caller may decide, with the caller as approver: NotFound outside their scope,
    /// Forbidden for their own request (BR-09) or for an account without an employee record.
    /// </summary>
    public static async Task<Result<(AttendanceRegularization Regularization, Employee Approver)>> FindToDecideAsync(
        Guid publicId,
        IRegularizationRepository regularizations,
        IUserContextService userContext,
        EmployeeScopeResolver scopes,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var regularization = await regularizations.FindAsync(publicId, scope, cancellationToken);
        if (regularization is null)
        {
            return RegularizationErrors.NotFound;
        }

        // Checked before anything else about the request, so holding both the requester and the approver
        // permission, or company-wide scope, never lets someone decide their own (BR-09).
        var approver = await userContext.FindCallerEmployeeAsync(regularizations, cancellationToken);
        if (approver is null)
        {
            return RegularizationErrors.NoEmployeeRecord;
        }

        if (regularization.IsRequestedBy(approver.Id))
        {
            return RegularizationErrors.SelfApproval;
        }

        return regularization.IsPending
            ? (regularization, approver)
            : RegularizationErrors.NotPending(regularization.Status);
    }
}
