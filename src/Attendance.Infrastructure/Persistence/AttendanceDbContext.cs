using Attendance.Domain.Auditing;
using Attendance.Domain.Capture;
using Attendance.Domain.Identity;
using Attendance.Domain.Leave;
using Attendance.Domain.Notifications;
using Attendance.Domain.Organization;
using Attendance.Domain.Overtime;
using Attendance.Domain.Periods;
using Attendance.Domain.Processing;
using Attendance.Domain.Reporting;
using Attendance.Domain.Scheduling;
using Attendance.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Infrastructure.Persistence;

public class AttendanceDbContext(DbContextOptions<AttendanceDbContext> options) : DbContext(options)
{
    // Identity and access
    public DbSet<User> Users => Set<User>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<UserRole> UserRoles => Set<UserRole>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    // Organization
    public DbSet<Department> Departments => Set<Department>();

    public DbSet<Designation> Designations => Set<Designation>();

    public DbSet<WorkLocation> WorkLocations => Set<WorkLocation>();

    public DbSet<Employee> Employees => Set<Employee>();

    // Shift, roster and holidays
    public DbSet<Shift> Shifts => Set<Shift>();

    public DbSet<WeeklyOffPattern> WeeklyOffPatterns => Set<WeeklyOffPattern>();

    public DbSet<WeeklyOffPatternDay> WeeklyOffPatternDays => Set<WeeklyOffPatternDay>();

    public DbSet<EmployeeShiftRoster> EmployeeShiftRosters => Set<EmployeeShiftRoster>();

    public DbSet<Holiday> Holidays => Set<Holiday>();

    public DbSet<HolidayLocation> HolidayLocations => Set<HolidayLocation>();

    // Attendance capture
    public DbSet<PunchLog> PunchLogs => Set<PunchLog>();

    public DbSet<AttendanceRegularization> AttendanceRegularizations => Set<AttendanceRegularization>();

    // Attendance processing
    public DbSet<AttendanceDaily> AttendanceDaily => Set<AttendanceDaily>();

    public DbSet<ProcessingRun> ProcessingRuns => Set<ProcessingRun>();

    // Leave
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();

    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();

    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();

    public DbSet<LeaveApplicationDay> LeaveApplicationDays => Set<LeaveApplicationDay>();

    public DbSet<LeaveApproval> LeaveApprovals => Set<LeaveApproval>();

    // Overtime (FR-5)
    public DbSet<OvertimeRule> OvertimeRules => Set<OvertimeRule>();

    public DbSet<OvertimeAuthorization> OvertimeAuthorizations => Set<OvertimeAuthorization>();

    public DbSet<OvertimeRecord> OvertimeRecords => Set<OvertimeRecord>();

    // Period lock, audit, notifications and report exports (FR-9.7, FR-10, FR-11, FR-12)
    public DbSet<AttendancePeriod> AttendancePeriods => Set<AttendancePeriod>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<ReportExport> ReportExports => Set<ReportExport>();

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AttendanceDbContext).Assembly);

        // Runs last so it covers every entity type, including ones without a configuration class.
        modelBuilder.ApplyCrossCuttingConventions();
    }
}
