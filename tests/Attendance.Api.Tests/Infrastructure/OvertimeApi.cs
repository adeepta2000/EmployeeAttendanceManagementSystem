using System.Net;
using Attendance.Application.Overtime;
using Attendance.Domain.Capture;
using Attendance.Domain.Overtime;
using Attendance.Domain.Scheduling;
using Attendance.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>Setup and reads for the overtime tests.</summary>
internal static class OvertimeApi
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Adds a rule for the org's department through the API: by default the working-day rule of the seeded
    /// company defaults (1.5×, 30 minutes, rounding down to 15), with no caps, from 2026.
    /// </summary>
    public static async Task<OvertimeRuleDto> CreateOvertimeRuleAsync(
        this ApiSession hr,
        TestOrg? org,
        DayType dayType = DayType.Working,
        decimal multiplier = 1.5m,
        int? dailyCap = null,
        int? monthlyCap = null,
        bool preApproval = false,
        DateOnly? from = null,
        DateOnly? to = null,
        string name = "Test rule")
    {
        var response = await hr.PostAsync("/api/overtime-rules", RuleBody(org, dayType, multiplier, dailyCap, monthlyCap, preApproval, from, to, name));
        return await response.ReadAsync<OvertimeRuleDto>(HttpStatusCode.Created);
    }

    public static object RuleBody(
        TestOrg? org,
        DayType dayType = DayType.Working,
        decimal multiplier = 1.5m,
        int? dailyCap = null,
        int? monthlyCap = null,
        bool preApproval = false,
        DateOnly? from = null,
        DateOnly? to = null,
        string name = "Test rule") => new
        {
            name,
            departmentId = org?.Department.PublicId,
            dayType,
            multiplier,
            minimumMinutes = 30,
            roundingMinutes = 15,
            roundingMode = OvertimeRoundingMode.Down,
            dailyCapMinutes = dailyCap,
            monthlyCapMinutes = monthlyCap,
            requiresPreApproval = preApproval,
            effectiveFrom = from ?? new DateOnly(2026, 1, 1),
            effectiveTo = to,
        };

    /// <summary>
    /// Stores an authorization in force for a past date straight in the database, as if the manager had raised it
    /// before the day (the API only takes today or later).
    /// </summary>
    public static Task AuthorizeOvertimeAsync(
        this AttendanceApiFactory api, TestEmployee employee, TestEmployee manager, DateOnly date, int minutes) =>
        api.QueryDbAsync(async db =>
        {
            var worker = await db.Employees.SingleAsync(e => e.Id == employee.Id, Ct);
            var boss = await db.Employees.SingleAsync(e => e.Id == manager.Id, Ct);
            db.OvertimeAuthorizations.Add(OvertimeAuthorization.Raise(worker, boss, date, minutes, "Planned", DateTime.UtcNow, today: date));
            return await db.SaveChangesAsync(Ct);
        });

    /// <summary>The employee's OT records, removed ones included, by date. Not tracked.</summary>
    public static Task<List<OvertimeRecord>> OvertimeRecordsAsync(this AttendanceApiFactory api, TestEmployee employee) =>
        api.QueryDbAsync(db => db.OvertimeRecords.AsNoTracking()
            .IgnoreQueryFilters()
            .Where(r => r.EmployeeId == employee.Id)
            .OrderBy(r => r.AttendanceDate)
            .ToListAsync(Ct));

    /// <summary>In at 09:00 and out at the given time on each date (local wall clock).</summary>
    public static Task WorkUntilAsync(this AttendanceApiFactory api, TestEmployee employee, params (DateOnly Date, int Hour, int Minute)[] days) =>
        api.AddPunchesAsync(
            employee,
            [
                .. days.SelectMany(d => new[]
                {
                    (d.Date.ToDateTime(new TimeOnly(9, 0)), PunchType.In),
                    (d.Date.ToDateTime(new TimeOnly(d.Hour, d.Minute)), PunchType.Out),
                }),
            ]);
}

/// <summary>
/// An org of its own with a line manager (Nusrat Jahan), her report (Rafiq Islam) on a 09:00–18:00 shift, and an
/// HR manager with an employee record of her own (Farhana Rahman) who configures OT and overrides caps.
/// </summary>
internal sealed record OvertimeTeam(
    TestOrg Org,
    TestEmployee ManagerRecord,
    TestEmployee EmployeeRecord,
    TestEmployee HrRecord,
    ApiSession Manager,
    ApiSession Employee,
    ApiSession Hr)
{
    public static async Task<OvertimeTeam> CreateAsync(AttendanceApiFactory api)
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org, firstName: "Nusrat", lastName: "Jahan");
        var employee = await api.CreateEmployeeAsync(org, manager, firstName: "Rafiq", lastName: "Islam");
        var hr = await api.CreateEmployeeAsync(org, firstName: "Farhana", lastName: "Rahman");
        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), manager, employee, hr);

        return new OvertimeTeam(
            org,
            manager,
            employee,
            hr,
            await api.SignInAsync(SystemRoles.Manager, manager),
            await api.SignInAsync(SystemRoles.Employee, employee),
            await api.SignInAsync(SystemRoles.HRManager, hr));
    }
}
