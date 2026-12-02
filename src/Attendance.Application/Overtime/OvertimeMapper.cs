using Attendance.Application.Organization;
using Attendance.Domain.Overtime;
using Riok.Mapperly.Abstractions;

namespace Attendance.Application.Overtime;

/// <summary>Entity-to-DTO mappings, generated at compile time by Mapperly (see <see cref="OrganizationMapper"/>).</summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
[UseStaticMapper(typeof(OrganizationMapper))]
internal static partial class OvertimeMapper
{
    /// <remarks>Needs <see cref="OvertimeRule.Department"/> loaded when the rule has one.</remarks>
    public static partial OvertimeRuleDto ToDto(this OvertimeRule rule);

    public static partial OvertimeRuleRef ToRef(this OvertimeRule rule);

    /// <remarks>Needs the employee, requester and canceller loaded.</remarks>
    public static partial OvertimeAuthorizationDto ToDto(this OvertimeAuthorization authorization);

    /// <remarks>Needs the employee, rule, approver and overrider loaded.</remarks>
    public static partial OvertimeRecordDto ToDto(this OvertimeRecord record);
}
