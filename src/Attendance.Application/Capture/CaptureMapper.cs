using Attendance.Application.Organization;
using Attendance.Domain.Capture;
using Riok.Mapperly.Abstractions;

namespace Attendance.Application.Capture;

/// <summary>Entity-to-DTO mappings, generated at compile time by Mapperly (see <see cref="OrganizationMapper"/>).</summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
[UseStaticMapper(typeof(OrganizationMapper))]
internal static partial class CaptureMapper
{
    /// <remarks>Needs <see cref="PunchLog.Employee"/> loaded.</remarks>
    public static partial PunchDto ToDto(this PunchLog punch);

    /// <remarks>
    /// Needs <see cref="AttendanceRegularization.Employee"/> and, once decided,
    /// <see cref="AttendanceRegularization.Approver"/> loaded.
    /// </remarks>
    public static partial RegularizationDto ToDto(this AttendanceRegularization regularization);
}
