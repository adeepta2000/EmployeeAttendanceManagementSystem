using Attendance.Application.Organization;
using Attendance.Domain.Leave;
using Riok.Mapperly.Abstractions;

namespace Attendance.Application.Leave;

/// <summary>Entity-to-DTO mappings, generated at compile time by Mapperly (see <see cref="OrganizationMapper"/>).</summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
[UseStaticMapper(typeof(OrganizationMapper))]
internal static partial class LeaveMapper
{
    public static partial LeaveTypeDto ToDto(this LeaveType leaveType);

    public static partial LeaveTypeRef ToRef(this LeaveType leaveType);

    /// <remarks>Needs <see cref="LeaveBalance.Employee"/> and <see cref="LeaveBalance.LeaveType"/> loaded.</remarks>
    public static partial LeaveBalanceDto ToDto(this LeaveBalance balance);

    /// <remarks>
    /// Needs the employee, leave type, days (removed ones included) and approvals with their approvers loaded.
    /// </remarks>
    [MapperIgnoreTarget(nameof(LeaveApplicationDto.Balances))]
    public static partial LeaveApplicationDto ToDto(this LeaveApplication application);

    public static partial LeaveApplicationDayDto ToDto(this LeaveApplicationDay day);

    public static partial LeaveApprovalDto ToDto(this LeaveApproval approval);
}
