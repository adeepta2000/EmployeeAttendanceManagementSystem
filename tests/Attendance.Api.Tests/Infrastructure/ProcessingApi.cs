using Attendance.Application.Common.Messaging;
using Attendance.Application.Processing;
using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>Direct database setup for processing tests, and a way to run processing the way a job does.</summary>
internal static class ProcessingApi
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Adds a shift straight to the database and makes it the employees' default: a one-hour break, 10 minutes'
    /// grace either side, a 240-minute half-day threshold and a punch window from 2 hours before to 4 after.
    /// </summary>
    public static async Task<long> AssignShiftAsync(
        this AttendanceApiFactory api, TimeOnly start, TimeOnly end, params TestEmployee[] employees)
    {
        var shift = new Shift
        {
            Code = AttendanceApiFactory.UniqueCode("S"),
            Name = "Processing test shift",
            StartTime = start,
            EndTime = end,
            BreakMinutes = 60,
            GraceInMinutes = 10,
            GraceOutMinutes = 10,
            HalfDayThresholdMinutes = 240,
            FullDayMinutes = 420,
            PunchWindowBeforeMinutes = 120,
            PunchWindowAfterMinutes = 240,
        };

        await api.QueryDbAsync(async db =>
        {
            db.Shifts.Add(shift);
            await db.SaveChangesAsync(Ct);
            var ids = employees.Select(e => e.Id).ToArray();
            return await db.Employees.Where(e => ids.Contains(e.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.DefaultShiftId, shift.Id), Ct);
        });

        return shift.Id;
    }

    /// <summary>Stores raw punches as a device import would, at Asia/Dhaka wall-clock times.</summary>
    public static Task AddPunchesAsync(this AttendanceApiFactory api, TestEmployee employee, params (DateTime Local, PunchType Type)[] punches) =>
        api.QueryDbAsync(async db =>
        {
            db.PunchLogs.AddRange(punches.Select(p => PunchLog.Import(
                employee.Id,
                BusinessTime.ToUtc(p.Local),
                p.Type,
                deviceId: "TEST",
                externalRef: Guid.NewGuid().ToString("N"),
                ipAddress: "127.0.0.1")));
            return await db.SaveChangesAsync(Ct);
        });

    /// <summary>Runs processing in its own DI scope, as the background job does.</summary>
    public static async Task<AttendanceProcessingSummary> ProcessAsync(
        this AttendanceApiFactory api, DateOnly from, DateOnly to, params TestEmployee[] employees)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ProcessAttendanceCommand, AttendanceProcessingSummary>>();
        return await handler.HandleAsync(new ProcessAttendanceCommand(from, to, [.. employees.Select(e => e.Id)]), Ct);
    }

    /// <summary>The employee's processed rows, removed ones included, by date. Not tracked.</summary>
    public static Task<List<AttendanceDaily>> DailyRowsAsync(this AttendanceApiFactory api, TestEmployee employee) =>
        api.QueryDbAsync(db => db.AttendanceDaily.AsNoTracking()
            .IgnoreQueryFilters()
            .Where(d => d.EmployeeId == employee.Id)
            .OrderBy(d => d.AttendanceDate)
            .ToListAsync(Ct));
}
