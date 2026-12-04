using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Common.Security;
using Attendance.Application.Leave.Abstractions;
using Attendance.Application.Leave.LeaveTypes;
using Attendance.Application.Organization.Abstractions;
using Attendance.Domain.Leave;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Leave.Balances;

/// <summary>
/// HR sets an employee's granted days of one leave type for one year (FR-6.2), opening the balance if it
/// doesn't exist. Taken and pending days are moved only by applications (BR-13). The employee must be in the
/// caller's scope (FR-8.3).
/// </summary>
/// <param name="AdjustmentDays">A manual correction; may be negative.</param>
public sealed record SetLeaveBalanceCommand(
    Guid EmployeeId,
    Guid LeaveTypeId,
    int Year,
    decimal OpeningDays,
    decimal AccruedDays,
    decimal CarriedForwardDays,
    decimal AdjustmentDays)
    : ICommand<Result<LeaveBalanceDto>>;

/// <summary>
/// Opens a year's balances for every active employee in the caller's scope employed that year, for one leave
/// type or every active one. Each opens with the type's annual entitlement and, where carry-forward is allowed,
/// the previous year's unused days up to the type's maximum. Balances that already exist are left alone, so
/// running it again only fills in employees who joined since.
/// </summary>
public sealed record InitializeLeaveBalancesCommand(int Year, Guid? LeaveTypeId) : ICommand<Result<LeaveBalanceInitializationResult>>;

/// <summary>
/// A page of the balances in the caller's scope (FR-8.3) for a year: an employee sees their own, a manager their
/// reporting tree's, HR everyone's.
/// </summary>
public sealed record ListLeaveBalancesQuery(
    int Year,
    Guid? EmployeeId = null,
    Guid? LeaveTypeId = null,
    int Page = 1,
    int PageSize = ListLeaveBalancesQuery.DefaultPageSize)
    : IQuery<PagedResult<LeaveBalanceDto>>
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

internal sealed class SetLeaveBalanceCommandValidator : AbstractValidator<SetLeaveBalanceCommand>
{
    public SetLeaveBalanceCommandValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.LeaveTypeId).NotEmpty();
        RuleFor(c => c.Year).InclusiveBetween(LeaveYear.Earliest, LeaveYear.Latest);
        RuleFor(c => c.OpeningDays).MustBeDays();
        RuleFor(c => c.AccruedDays).MustBeDays();
        RuleFor(c => c.CarriedForwardDays).MustBeDays();
        RuleFor(c => c.AdjustmentDays)
            .Must(days => Math.Abs(days) <= LeaveType.MaxDays && days == decimal.Round(days, 2))
            .WithMessage($"'Adjustment Days' must be within ±{LeaveType.MaxDays}, to two decimals.");
    }
}

internal sealed class InitializeLeaveBalancesCommandValidator : AbstractValidator<InitializeLeaveBalancesCommand>
{
    public InitializeLeaveBalancesCommandValidator()
    {
        RuleFor(c => c.Year).InclusiveBetween(LeaveYear.Earliest, LeaveYear.Latest);
        RuleFor(c => c.LeaveTypeId).NotEqual(Guid.Empty);
    }
}

internal sealed class ListLeaveBalancesQueryValidator : AbstractValidator<ListLeaveBalancesQuery>
{
    public ListLeaveBalancesQueryValidator()
    {
        RuleFor(q => q.Year).InclusiveBetween(LeaveYear.Earliest, LeaveYear.Latest);
        RuleFor(q => q.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(q => q.LeaveTypeId).NotEqual(Guid.Empty);
        RuleFor(q => q.Page).InclusiveBetween(1, 100_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListLeaveBalancesQuery.MaxPageSize);
    }
}

internal sealed class SetLeaveBalanceCommandHandler(
    ILeaveBalanceRepository balances,
    IEmployeeRepository employees,
    IMasterDataRepository<LeaveType> leaveTypes,
    EmployeeScopeResolver scopes,
    IUserContextService userContext,
    IUnitOfWork unitOfWork)
    : ICommandHandler<SetLeaveBalanceCommand, Result<LeaveBalanceDto>>
{
    public async Task<Result<LeaveBalanceDto>> HandleAsync(SetLeaveBalanceCommand command, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var employee = await employees.FindAsync(command.EmployeeId, scope, cancellationToken);
        if (employee is null)
        {
            return LeaveBalanceErrors.EmployeeNotFound;
        }

        if ((await userContext.GetCurrentAsync(cancellationToken)).EmployeeId == employee.Id)
        {
            return LeaveBalanceErrors.SelfChange;
        }

        var leaveType = await leaveTypes.FindAsync(command.LeaveTypeId, cancellationToken);
        if (leaveType is null)
        {
            return LeaveBalanceErrors.LeaveTypeNotFound;
        }

        var balance = (await balances.FindAsync(employee.Id, leaveType.Id, [command.Year], cancellationToken)).SingleOrDefault();
        try
        {
            if (balance is null)
            {
                balance = LeaveBalance.Open(
                    employee.Id, leaveType, command.Year, command.OpeningDays, command.AccruedDays, command.CarriedForwardDays, command.AdjustmentDays);
                balances.Add(balance);
            }
            else
            {
                balance.SetEntitlement(command.OpeningDays, command.AccruedDays, command.CarriedForwardDays, command.AdjustmentDays);
            }
        }
        catch (InvalidOperationException exception)
        {
            return LeaveBalanceErrors.Invalid(exception.Message);
        }

        // A concurrent submit moving the pending days fails one of the two saves with a 409; the caller retries.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // The employee is tracked, so EF has filled in the new balance's Employee navigation.
        return balance.ToDto();
    }
}

internal sealed class InitializeLeaveBalancesCommandHandler(
    ILeaveBalanceRepository balances,
    IMasterDataRepository<LeaveType> leaveTypes,
    EmployeeScopeResolver scopes,
    IUnitOfWork unitOfWork)
    : ICommandHandler<InitializeLeaveBalancesCommand, Result<LeaveBalanceInitializationResult>>
{
    public async Task<Result<LeaveBalanceInitializationResult>> HandleAsync(
        InitializeLeaveBalancesCommand command, CancellationToken cancellationToken)
    {
        IReadOnlyList<LeaveType> types;
        if (command.LeaveTypeId is { } leaveTypeId)
        {
            if (await leaveTypes.FindAsync(leaveTypeId, cancellationToken) is not { } leaveType)
            {
                return LeaveBalanceErrors.LeaveTypeNotFound;
            }

            types = [leaveType];
        }
        else
        {
            var activeIds = (await leaveTypes.ListAsync(isActive: true, cancellationToken)).Select(t => t.PublicId).ToArray();
            types = await leaveTypes.FindManyAsync(activeIds, cancellationToken);
        }

        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        var employeeIds = await balances.FindEmployeeIdsForYearAsync(command.Year, scope, cancellationToken);
        var typeIds = types.Select(t => t.Id).ToArray();

        var existing = (await balances.ListForYearAsync(command.Year, typeIds, cancellationToken))
            .Select(b => (b.EmployeeId, b.LeaveTypeId))
            .ToHashSet();
        var previousYear = command.Year > LeaveYear.Earliest
            ? (await balances.ListForYearAsync(command.Year - 1, typeIds, cancellationToken))
                .ToDictionary(b => (b.EmployeeId, b.LeaveTypeId), b => b.AvailableDays)
            : [];

        var created = new List<LeaveBalance>();
        var skipped = 0;
        foreach (var leaveType in types)
        {
            foreach (var employeeId in employeeIds)
            {
                if (existing.Contains((employeeId, leaveType.Id)))
                {
                    skipped++;
                    continue;
                }

                var unused = previousYear.GetValueOrDefault((employeeId, leaveType.Id));
                var carried = leaveType.AllowCarryForward ? Math.Clamp(unused, 0, leaveType.MaxCarryForwardDays) : 0;
                created.Add(LeaveBalance.Open(employeeId, leaveType, command.Year, leaveType.AnnualEntitlementDays, 0, carried, 0));
            }
        }

        balances.AddRange(created);

        // A concurrent run opening the same balance hits the unique key: a 409, and running it again finishes the job.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new LeaveBalanceInitializationResult(command.Year, created.Count, skipped);
    }
}

internal sealed class ListLeaveBalancesQueryHandler(ILeaveBalanceRepository balances, EmployeeScopeResolver scopes)
    : IQueryHandler<ListLeaveBalancesQuery, PagedResult<LeaveBalanceDto>>
{
    public async Task<PagedResult<LeaveBalanceDto>> HandleAsync(ListLeaveBalancesQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.GetEmployeeScopeAsync(cancellationToken);
        return (await balances.ListAsync(query, scope, cancellationToken)).Map(b => b.ToDto());
    }
}
