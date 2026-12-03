using Attendance.Domain.Periods;
using Attendance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>
/// Locks and unlocks attendance months (FR-10.1) straight in the <c>AttendancePeriods</c> table, so a test can lock a
/// month the API wouldn't (one that hasn't ended yet) and the app's real lock checks see it. Tests share the
/// database, so lock a month no other test uses, and unlock it in a <c>finally</c>.
/// </summary>
public sealed class TestPeriodLocks(AttendanceApiFactory api)
{
    private readonly SemaphoreSlim _userGate = new(1, 1);
    private TestUser? _lockUser;

    public async Task LockAsync(int year, int month)
    {
        var userId = await LockUserIdAsync();
        await WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            // "today" after the month's end, so a future month passes the "has it ended" rule.
            var afterTheMonth = new DateOnly(year, month, 1).AddMonths(1);
            var period = await db.AttendancePeriods.SingleOrDefaultAsync(p => p.Year == year && p.Month == month, Ct);
            if (period is null)
            {
                db.AttendancePeriods.Add(AttendancePeriod.Lock(year, month, userId, now, afterTheMonth));
            }
            else if (!period.IsLocked)
            {
                period.Lock(userId, now, afterTheMonth);
            }

            await db.SaveChangesAsync(Ct);
        });
    }

    public async Task UnlockAsync(int year, int month)
    {
        var userId = await LockUserIdAsync();
        await WithDbAsync(async db =>
        {
            var period = await db.AttendancePeriods.SingleOrDefaultAsync(p => p.Year == year && p.Month == month, Ct);
            if (period is { IsLocked: true })
            {
                period.Unlock(userId, DateTime.UtcNow, "Test finished");
                await db.SaveChangesAsync(Ct);
            }
        });
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task WithDbAsync(Func<AttendanceDbContext, Task> work)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<AttendanceDbContext>());
    }

    private async Task<long> LockUserIdAsync()
    {
        await _userGate.WaitAsync(Ct);
        try
        {
            _lockUser ??= await api.CreateUserAsync();
            var publicId = _lockUser.PublicId;
            return await api.QueryDbAsync(db => db.Users.Where(u => u.PublicId == publicId).Select(u => u.Id).SingleAsync(Ct));
        }
        finally
        {
            _userGate.Release();
        }
    }
}
