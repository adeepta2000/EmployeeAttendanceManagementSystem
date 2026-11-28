using Attendance.Application.Organization;
using Attendance.Application.Scheduling;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;
using Riok.Mapperly.Abstractions;

namespace Attendance.Application.Processing.Daily;

/// <summary>Entity-to-DTO mappings, generated at compile time by Mapperly (see <see cref="OrganizationMapper"/>).</summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
[UseStaticMapper(typeof(OrganizationMapper))]
[UseStaticMapper(typeof(SchedulingMapper))]
internal static partial class AttendanceDailyMapper
{
    /// <remarks>Needs <see cref="AttendanceDaily.Employee"/> with its department, and <see cref="AttendanceDaily.Shift"/>, loaded.</remarks>
    [MapProperty(new[] { nameof(AttendanceDaily.Employee), nameof(Employee.Department) }, nameof(AttendanceDailyDto.Department))]
    public static partial AttendanceDailyDto ToDto(this AttendanceDaily daily);

    private static partial OrgUnitRef ToRef(Department department);
}
