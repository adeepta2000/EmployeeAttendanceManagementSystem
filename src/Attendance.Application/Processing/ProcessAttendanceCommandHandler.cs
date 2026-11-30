using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Processing.Abstractions;
using Attendance.Application.Scheduling.Abstractions;
using Attendance.Domain.Common;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Microsoft.Extensions.Logging;

namespace Attendance.Application.Processing;

/// <summary>
/// The processing engine's pipeline (spec §2.7): per batch of employees, load the calendar, punches and
/// approved regularizations in a fixed number of queries, run <see cref="AttendanceCalculator"/> for every
/// employee-date, and upsert AttendanceDaily on its natural key (EmployeeId, AttendanceDate).
/// </summary>
/// <remarks>
/// <para>Each batch saves in one transaction. A unique-key clash with a concurrent run (two runs inserting
/// the same employee-date) reloads the batch and tries again: the other run's rows are then updated or left
/// alone, so both converge on the same values.</para>
/// <para>Approved leave (FR-6.6) comes from the leave days of finally approved applications: the calculator
/// makes a full day OnLeave and applies BR-11 to a half day, and the row links the application.</para>
/// <para>Not yet: OvertimeRecords and the monthly OT cap (Phase 5), and skipping dates in a locked period
/// (Phase 6, FR-10.1).</para>
/// </remarks>
internal sealed class ProcessAttendanceCommandHandler(
    IAttendanceProcessingRepository repository,
    IProcessingRunRepository runs,
    ICalendarRepository calendars,
    IOvertimeRuleProvider overtimeRules,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<ProcessAttendanceCommandHandler> logger)
    : ICommandHandler<ProcessAttendanceCommand, AttendanceProcessingSummary>
{
    /// <summary>Employees per transaction: up to 9,200 employee-days for a 92-day range.</summary>
    internal const int BatchSize = 100;

    private const int MaxAttempts = 3;

    public async Task<AttendanceProcessingSummary> HandleAsync(ProcessAttendanceCommand command, CancellationToken cancellationToken)
    {
        var employees = await repository.FindEmployeesAsync(command.EmployeeIds, command.FromDate, command.ToDate, cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var processedBy = command.ProcessedBy ?? AttendanceDaily.SystemActor;

        await UpdateRunAsync(
            command.RunId,
            run => run.Start(employees.Count, employees.Sum(e => e.EmployedDays(command.FromDate, command.ToDate)), nowUtc),
            cancellationToken);

        var summary = AttendanceProcessingSummary.Empty;
        try
        {
            summary = await ProcessAllAsync(employees, command, nowUtc, processedBy, cancellationToken);
        }
        catch (Exception exception) when (command.RunId is not null && exception is not OperationCanceledException)
        {
            await MarkFailedAsync(command.RunId.Value);
            throw;
        }

        await UpdateRunAsync(command.RunId, run => run.Complete(summary.ToCounts(), timeProvider.GetUtcNow().UtcDateTime), cancellationToken);

        logger.LogInformation(
            "Processed attendance {From} to {To}: {EmployeeCount} employees, {DayCount} days, {Created} created, {Updated} updated, {Unchanged} unchanged, {Removed} removed, {Anomalies} anomalies, {Pending} pending",
            command.FromDate, command.ToDate, summary.EmployeeCount, summary.DayCount, summary.Created, summary.Updated,
            summary.Unchanged, summary.Removed, summary.Anomalies, summary.Pending);

        return summary;
    }

    private async Task<AttendanceProcessingSummary> ProcessAllAsync(
        IReadOnlyList<ProcessingEmployee> employees,
        ProcessAttendanceCommand command,
        DateTime nowUtc,
        string processedBy,
        CancellationToken cancellationToken)
    {
        var summary = AttendanceProcessingSummary.Empty;
        foreach (var batch in employees.Chunk(BatchSize))
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    summary = summary.Add(await ProcessBatchAsync(batch, command.FromDate, command.ToDate, nowUtc, processedBy, cancellationToken));
                    break;
                }
                catch (Exception exception) when (exception is DuplicateKeyException or ConcurrencyConflictException && attempt < MaxAttempts)
                {
                    logger.LogWarning(
                        "Attendance processing of {EmployeeCount} employees clashed with a concurrent run (attempt {Attempt}); retrying",
                        batch.Length, attempt);
                }
                finally
                {
                    // Keep the change tracker to one batch, and start a retry from the database.
                    unitOfWork.DiscardChanges();
                }
            }

            var soFar = summary;
            await UpdateRunAsync(command.RunId, run => run.Report(soFar.ToCounts()), cancellationToken);
        }

        return summary;
    }

    /// <summary>Loads the run, changes it and saves it on its own, outside any batch's transaction.</summary>
    private async Task UpdateRunAsync(long? runId, Action<ProcessingRun> change, CancellationToken cancellationToken)
    {
        if (runId is not { } id)
        {
            return;
        }

        try
        {
            if (await runs.FindAsync(id, cancellationToken) is { } run)
            {
                change(run);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }
        finally
        {
            unitOfWork.DiscardChanges();
        }
    }

    /// <summary>Records the failure even when the run was cancelled mid-way; never hides the original exception.</summary>
    private async Task MarkFailedAsync(long runId)
    {
        try
        {
            unitOfWork.DiscardChanges();
            await UpdateRunAsync(runId, run => run.Fail(timeProvider.GetUtcNow().UtcDateTime), CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not mark processing run {RunId} as failed", runId);
        }
    }

    private async Task<AttendanceProcessingSummary> ProcessBatchAsync(
        ProcessingEmployee[] batch, DateOnly from, DateOnly to, DateTime nowUtc, string processedBy, CancellationToken cancellationToken)
    {
        var ids = batch.Select(e => e.Id).ToArray();
        var nowLocal = BusinessTime.ToLocal(nowUtc);

        // The day either side as well: the neighbours' shifts trim each date's punch window, and a night shift's
        // punches run into the next calendar day (BR-12). No window reaches further than the day either side.
        var calendar = new CalendarService(await calendars.LoadAsync(ids, from.AddDays(-1), to.AddDays(1), cancellationToken));
        var punches = (await repository.LoadPunchesAsync(
                ids, from.AddDays(-1).ToDateTime(TimeOnly.MinValue), to.AddDays(2).ToDateTime(TimeOnly.MinValue), cancellationToken))
            .ToLookup(p => (p.EmployeeId, DateOnly.FromDateTime(p.TimeLocal)), p => new RawPunch(p.TimeLocal, p.Type));
        var regularizations = (await repository.LoadApprovedRegularizationsAsync(ids, from, to, cancellationToken))
            .GroupBy(r => (r.EmployeeId, r.AttendanceDate))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ApprovedAtUtc).ThenByDescending(r => r.Id).First());
        var leaveDays = (await repository.LoadApprovedLeaveDaysAsync(ids, from, to, cancellationToken))
            .ToDictionary(d => (d.EmployeeId, d.Date));
        var existing = (await repository.LoadDailyAsync(ids, from, to, cancellationToken))
            .ToDictionary(d => (d.EmployeeId, d.AttendanceDate));

        int days = 0, created = 0, updated = 0, unchanged = 0, removed = 0, anomalies = 0, pending = 0;

        foreach (var employee in batch)
        {
            for (var date = from; date <= to; date = date.AddDays(1))
            {
                var key = (employee.Id, date);
                var row = existing.GetValueOrDefault(key);

                if (!employee.IsEmployedOn(date))
                {
                    if (row?.Remove() == true)
                    {
                        removed++;
                    }

                    continue;
                }

                var day = calendar.GetDay(employee.Id, date);
                var shift = day.Shift?.ToTerms();
                var regularization = regularizations.GetValueOrDefault(key);
                var leave = leaveDays.GetValueOrDefault(key);

                var result = AttendanceCalculator.Calculate(new AttendanceInput
                {
                    AttendanceDate = date,
                    DayType = day.DayType,
                    Shift = shift,
                    Window = PunchWindow.For(
                        date,
                        shift,
                        calendar.GetEffectiveShift(employee.Id, date.AddDays(-1))?.ToTerms(),
                        calendar.GetEffectiveShift(employee.Id, date.AddDays(1))?.ToTerms()),
                    Punches = [.. punches[(employee.Id, date.AddDays(-1))], .. punches[key], .. punches[(employee.Id, date.AddDays(1))]],
                    Regularization = regularization is null
                        ? null
                        : new RegularizedTimes(regularization.RequestedInLocal, regularization.RequestedOutLocal),
                    Leave = leave?.Portion,
                    Overtime = overtimeRules.Find(day.DayType, employee.DepartmentId, date),
                    NowLocal = nowLocal,
                });

                days++;
                anomalies += result.HasAnomaly ? 1 : 0;
                pending += result.Status == AttendanceStatus.Pending ? 1 : 0;

                if (row is null)
                {
                    repository.Add(AttendanceDaily.Create(employee.Id, day.Shift?.Id, result, nowUtc, processedBy, leave?.LeaveApplicationId));
                    created++;
                }
                else if (row.Apply(day.Shift?.Id, result, nowUtc, processedBy, leave?.LeaveApplicationId))
                {
                    updated++;
                }
                else
                {
                    unchanged++;
                }

                regularization?.MarkApplied();
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new AttendanceProcessingSummary(batch.Length, days, created, updated, unchanged, removed, anomalies, pending);
    }
}
