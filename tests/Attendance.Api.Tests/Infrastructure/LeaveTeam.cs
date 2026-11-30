using Attendance.Application.Leave;
using Attendance.Infrastructure.Persistence.Seeding;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>
/// An org of its own with a line manager (Nusrat Jahan), her report (Rafiq Islam), an HR manager without an
/// employee record who configures leave, a leave type and Rafiq's balance of it.
/// </summary>
internal sealed record LeaveTeam(
    TestOrg Org,
    TestEmployee ManagerRecord,
    TestEmployee EmployeeRecord,
    ApiSession Manager,
    ApiSession Employee,
    ApiSession Hr,
    LeaveTypeDto LeaveType)
{
    public static async Task<LeaveTeam> CreateAsync(
        AttendanceApiFactory api,
        int balanceYear,
        decimal balanceDays = 10,
        bool requiresHrApproval = false,
        bool requiresAttachment = false,
        int noticeDays = 0)
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org, firstName: "Nusrat", lastName: "Jahan");
        var employee = await api.CreateEmployeeAsync(org, manager, firstName: "Rafiq", lastName: "Islam");
        var hr = await api.SignInAsync(SystemRoles.HRManager);

        var leaveType = await hr.CreateLeaveTypeAsync(
            requiresHrApproval: requiresHrApproval, requiresAttachment: requiresAttachment, noticeDays: noticeDays);
        await hr.SetBalanceAsync(employee, leaveType, balanceYear, balanceDays);

        return new LeaveTeam(
            org,
            manager,
            employee,
            await api.SignInAsync(SystemRoles.Manager, manager),
            await api.SignInAsync(SystemRoles.Employee, employee),
            hr,
            leaveType);
    }
}
