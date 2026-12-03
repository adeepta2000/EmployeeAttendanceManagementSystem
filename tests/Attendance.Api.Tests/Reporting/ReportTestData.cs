using Attendance.Api.Tests.Infrastructure;
using Attendance.Domain.Capture;
using Attendance.Infrastructure.Persistence.Seeding;

namespace Attendance.Api.Tests.Reporting;

/// <summary>
/// A department with a line manager (Nusrat) and her two reports, processed for Monday 6 and Tuesday 7 October 2025
/// on a 09:00–18:00 shift: Rafiq came in 20 minutes late on the 6th, Salma stayed until 19:40 (60 OT minutes after
/// rounding, 90 at 1.5×), Nusrat didn't punch; nobody punched on the 7th. Another department's employee (Karim) is
/// processed too, outside Nusrat's tree. Every report test makes its own, so figures are exact within a department.
/// </summary>
internal sealed record ReportTeam(
    TestOrg Org, TestOrg OtherOrg, TestEmployee Nusrat, TestEmployee Rafiq, TestEmployee Salma, TestEmployee Karim)
{
    public static readonly DateOnly Monday = new(2025, 10, 6);
    public static readonly DateOnly Tuesday = new(2025, 10, 7);

    public static async Task<ReportTeam> CreateAsync(AttendanceApiFactory api)
    {
        var org = await api.CreateOrgAsync();
        var otherOrg = await api.CreateOrgAsync();
        var nusrat = await api.CreateEmployeeAsync(org, firstName: "Nusrat", lastName: "Jahan");
        var rafiq = await api.CreateEmployeeAsync(org, nusrat, firstName: "Rafiq", lastName: "Islam");
        var salma = await api.CreateEmployeeAsync(org, nusrat, firstName: "Salma", lastName: "Begum");
        var karim = await api.CreateEmployeeAsync(otherOrg, firstName: "Karim", lastName: "Hossain");

        await api.AssignShiftAsync(new TimeOnly(9, 0), new TimeOnly(18, 0), nusrat, rafiq, salma, karim);
        await api.AddPunchesAsync(rafiq, (At(Monday, 9, 20), PunchType.In), (At(Monday, 18, 0), PunchType.Out));
        await api.AddPunchesAsync(salma, (At(Monday, 9, 0), PunchType.In), (At(Monday, 19, 40), PunchType.Out));
        await api.AddPunchesAsync(karim, (At(Monday, 9, 30), PunchType.In), (At(Monday, 18, 0), PunchType.Out));
        await api.ProcessAsync(Monday, Tuesday, nusrat, rafiq, salma, karim);

        return new ReportTeam(org, otherOrg, nusrat, rafiq, salma, karim);
    }

    public Task<ApiSession> SignInManagerAsync(AttendanceApiFactory api) => api.SignInAsync(SystemRoles.Manager, Nusrat);

    private static DateTime At(DateOnly date, int hour, int minute) => date.ToDateTime(new TimeOnly(hour, minute));
}
