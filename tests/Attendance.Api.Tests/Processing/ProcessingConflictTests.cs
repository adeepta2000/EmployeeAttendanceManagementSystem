using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Processing;
using Attendance.Domain.Capture;
using Attendance.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Attendance.Api.Tests.Processing;

/// <summary>
/// Concurrent work on the same rows. <see cref="IDeadlockDetector"/> recognizes a deadlock, whether a query or a save
/// (<see cref="TransientConflictException"/>) was the victim, and a request hit by one gets a 409. Processing redoes a batch that clashed with another run, so two overlapping runs (a nightly
/// run, a recalculation, a manual run) both finish with the values one run alone would store. Dates are 19–23 October
/// 2026, which no test locks.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ProcessingConflictTests(AttendanceApiFactory api)
{
    private const int DeadlockError = 1205;

    /// <summary><c>ProcessAttendanceCommandHandler.MaxAttempts</c>.</summary>
    private const int MaxAttempts = 5;

    private static readonly DateOnly Monday = new(2026, 10, 19);
    private static readonly DateOnly Friday = new(2026, 10, 23);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_query_chosen_as_deadlock_victim_is_recognized_and_a_request_gets_a_409()
    {
        // A set-based statement read back through SqlQuery, as in the roster bulk assignment.
        var error = await CauseDeadlockAsync((victim, row) => Task.FromResult<Func<Task>>(() =>
            victim.GetRequiredService<AttendanceDbContext>().Database
                .SqlQuery<long>($"UPDATE Departments SET Name = N'Changed by the victim' OUTPUT inserted.Id AS Value WHERE Id = {row}")
                .ToListAsync(Ct)));

        error.Should().BeOfType<SqlException>("EF reports a query's deadlock while reading rows, untranslated")
            .Which.Number.Should().Be(DeadlockError);
        api.Services.GetRequiredService<IDeadlockDetector>().IsDeadlock(error).Should().BeTrue();
        (await StatusForAsync(error)).Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task A_save_chosen_as_deadlock_victim_throws_TransientConflictException_and_a_request_gets_a_409()
    {
        var error = await CauseDeadlockAsync(async (victim, row) =>
        {
            // Loaded before any lock is taken, so the deadlock happens in the save, not in this read.
            var department = await victim.GetRequiredService<AttendanceDbContext>().Departments.SingleAsync(d => d.Id == row, Ct);
            return () =>
            {
                department.Name = "Changed by the victim";
                return victim.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
            };
        });

        error.Should().BeOfType<TransientConflictException>();
        api.Services.GetRequiredService<IDeadlockDetector>().IsDeadlock(error).Should().BeTrue();
        (await StatusForAsync(error)).Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public void Other_failures_are_not_deadlocks()
    {
        var detector = api.Services.GetRequiredService<IDeadlockDetector>();

        detector.IsDeadlock(new InvalidOperationException("Something else.", new TimeoutException())).Should().BeFalse();
        detector.IsDeadlock(new DuplicateKeyException("Taken.", new InvalidOperationException())).Should().BeFalse();
    }

    [Fact]
    public async Task A_batch_rolled_back_by_a_deadlock_is_processed_again_with_the_same_values()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), employee);
        await AddWorkWeekAsync(employee);

        AttendanceProcessingSummary summary;
        api.TransientFaults.FailNextAttendanceSaves(2);
        try
        {
            summary = await api.ProcessAsync(Monday, Friday, employee);
        }
        finally
        {
            api.TransientFaults.Reset();
        }

        summary.Created.Should().Be(5, "the third attempt saved the batch");
        (await api.DailyRowsAsync(employee)).Should().HaveCount(5);

        var again = await api.ProcessAsync(Monday, Friday, employee);
        again.Should().Be(summary with { Created = 0, Unchanged = 5 }, "the retried batch stored what a clean run calculates");
    }

    [Fact]
    public async Task Processing_gives_up_after_the_last_attempt_and_stores_nothing()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), employee);
        await AddWorkWeekAsync(employee);

        api.TransientFaults.FailNextAttendanceSaves(MaxAttempts);
        try
        {
            var process = () => api.ProcessAsync(Monday, Friday, employee);

            await process.Should().ThrowAsync<TransientConflictException>();
            api.TransientFaults.Remaining.Should().Be(0, $"every one of the {MaxAttempts} attempts was tried");
        }
        finally
        {
            api.TransientFaults.Reset();
        }

        (await api.DailyRowsAsync(employee)).Should().BeEmpty();
    }

    [Fact]
    public async Task Two_runs_over_the_same_employees_at_once_both_finish_with_one_runs_values()
    {
        var org = await api.CreateOrgAsync();
        var employees = new TestEmployee[8];
        for (var i = 0; i < employees.Length; i++)
        {
            employees[i] = await api.CreateEmployeeAsync(org);
            await AddWorkWeekAsync(employees[i]);
        }

        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), employees);
        var days = employees.Length * 5;

        // Both insert the same rows...
        var inserts = await Task.WhenAll(api.ProcessAsync(Monday, Friday, employees), api.ProcessAsync(Monday, Friday, employees));
        inserts.Should().AllSatisfy(s => s.DayCount.Should().Be(days));

        // ...then both correct the same rows.
        var ids = employees.Select(e => e.Id).ToArray();
        await api.QueryDbAsync(db => db.AttendanceDaily
            .Where(d => ids.Contains(d.EmployeeId))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.WorkedMinutes, 0), Ct));
        var updates = await Task.WhenAll(api.ProcessAsync(Monday, Friday, employees), api.ProcessAsync(Monday, Friday, employees));
        updates.Should().AllSatisfy(s => s.DayCount.Should().Be(days));

        var settled = await api.ProcessAsync(Monday, Friday, employees);
        settled.Created.Should().Be(0);
        settled.Updated.Should().Be(0);
        settled.Unchanged.Should().Be(days);
    }

    /// <summary>
    /// Two sessions each update a department row of their own, then ask for the other's; the victim (the lower deadlock
    /// priority) closes the cycle with the statement <paramref name="victim"/> prepares, given the victim's services and
    /// the row it will ask for. Returns the exception that statement threw.
    /// </summary>
    private async Task<Exception> CauseDeadlockAsync(Func<IServiceProvider, long, Task<Func<Task>>> victim)
    {
        var winnersRow = (await api.CreateOrgAsync()).Department.Id;
        var victimsRow = (await api.CreateOrgAsync()).Department.Id;

        await using var observerScope = api.Services.CreateAsyncScope();
        await using var winnerScope = api.Services.CreateAsyncScope();
        await using var victimScope = api.Services.CreateAsyncScope();
        var observer = observerScope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var winnerDb = winnerScope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var victimDb = victimScope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var closeTheCycle = await victim(victimScope.ServiceProvider, winnersRow);

        await using var winnerTransaction = await winnerDb.Database.BeginTransactionAsync(Ct);
        await using var victimTransaction = await victimDb.Database.BeginTransactionAsync(Ct);
        // On their own: a SET inside a parameterized statement (sp_executesql) ends with it.
        await winnerDb.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY HIGH;", Ct);
        await victimDb.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY LOW;", Ct);
        await winnerDb.Database.ExecuteSqlAsync($"UPDATE Departments SET Name = N'Locked by the winner' WHERE Id = {winnersRow};", Ct);
        await victimDb.Database.ExecuteSqlAsync($"UPDATE Departments SET Name = N'Locked by the victim' WHERE Id = {victimsRow};", Ct);
        var winnerSession = await SessionIdAsync(winnerDb);
        var victimSession = await SessionIdAsync(victimDb);

        // The winner waits for the victim's row; once it is blocked, the victim asks for the winner's.
        var winnerWaits = winnerDb.Database.ExecuteSqlAsync(
            $"UPDATE Departments SET Name = N'Changed by the winner' WHERE Id = {victimsRow};", Ct);
        await WaitUntilBlockedAsync(observer, winnerSession, victimSession);

        var thrown = await closeTheCycle.Should().ThrowAsync<Exception>();
        (await winnerWaits).Should().Be(1, "SQL Server rolled the victim back, so the winner gets the row");
        await winnerTransaction.RollbackAsync(Ct);
        return thrown.Which;
    }

    private async Task<int> StatusForAsync(Exception exception)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IExceptionHandler>().Single();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

        (await handler.TryHandleAsync(context, exception, Ct)).Should().BeTrue();
        return context.Response.StatusCode;
    }

    private static Task<int> SessionIdAsync(AttendanceDbContext db) =>
        db.Database.SqlQuery<int>($"SELECT CAST(@@SPID AS int) AS Value").SingleAsync(Ct);

    private static async Task WaitUntilBlockedAsync(AttendanceDbContext observer, int session, int blockedBy)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var blocked = await observer.Database.SqlQuery<int>(
                $"SELECT COUNT(*) AS Value FROM sys.dm_exec_requests WHERE session_id = {session} AND blocking_session_id = {blockedBy}")
                .SingleAsync(Ct);
            if (blocked > 0)
            {
                return;
            }

            await Task.Delay(25, Ct);
        }

        throw new TimeoutException($"Session {session} never waited for session {blockedBy}.");
    }

    private Task AddWorkWeekAsync(TestEmployee employee) => api.AddPunchesAsync(
        employee,
        (At(Monday, 8, 55), PunchType.In),
        (At(Monday, 18, 5), PunchType.Out),
        (At(Monday.AddDays(1), 9, 20), PunchType.In),
        (At(Monday.AddDays(1), 19, 45), PunchType.Out),
        (At(Monday.AddDays(2), 9, 0), PunchType.In),
        (At(Friday, 9, 0), PunchType.In),
        (At(Friday, 12, 0), PunchType.Out));

    private static DateTime At(DateOnly date, int hour, int minute) => date.ToDateTime(new TimeOnly(hour, minute));
}
