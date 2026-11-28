using Attendance.Domain.Common;
using Attendance.Domain.Organization;

namespace Attendance.Domain.Tests.Capture;

internal static class CaptureTestData
{
    /// <summary>An employee with a given internal ID, as if loaded from the database.</summary>
    public static Employee Employee(long id, string firstName = "Rafiq")
    {
        var employee = new Employee
        {
            EmployeeCode = $"NW-{id:000}",
            FirstName = firstName,
            LastName = "Islam",
            DateOfBirth = new DateOnly(1995, 4, 12),
            Gender = Gender.Male,
            JoiningDate = new DateOnly(2024, 1, 1),
            EmploymentType = EmploymentType.Permanent,
        };

        // Ids are set by the database; a domain test stands in for it.
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(employee, id);
        return employee;
    }
}
