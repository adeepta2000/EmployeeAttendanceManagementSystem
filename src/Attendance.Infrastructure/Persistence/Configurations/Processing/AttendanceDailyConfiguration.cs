using Attendance.Domain.Processing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Attendance.Infrastructure.Persistence.Configurations.Processing;

internal sealed class AttendanceDailyConfiguration : IEntityTypeConfiguration<AttendanceDaily>
{
    /// <summary>Spec §3.2 idempotency key: one row per employee and date, live or removed (FR-4.5).</summary>
    public const string EmployeeDateIndex = "UX_AttendanceDaily_Employee_Date";

    /// <summary>Spec §3.2 index for the daily register and the anomaly and absence lists.</summary>
    public const string DateStatusIndex = "IX_AttendanceDaily_Date_Status";

    public void Configure(EntityTypeBuilder<AttendanceDaily> builder)
    {
        builder.ToTable("AttendanceDaily");

        builder.Property(d => d.AnomalyNote).HasMaxLength(AttendanceDaily.AnomalyNoteMaxLength);
        builder.Property(d => d.ProcessedBy).HasMaxLength(AttendanceDaily.ProcessedByMaxLength);

        builder.HasOne(d => d.Employee)
            .WithMany()
            .HasForeignKey(d => d.EmployeeId);

        builder.HasOne(d => d.Shift)
            .WithMany()
            .HasForeignKey(d => d.ShiftId);

        builder.HasOne(d => d.LeaveApplication)
            .WithMany()
            .HasForeignKey(d => d.LeaveApplicationId);

        // Also serves the EmployeeId foreign key. Not filtered on IsDeleted: a removed row is restored, not duplicated.
        builder.HasIndex(d => new { d.EmployeeId, d.AttendanceDate })
            .IsUnique()
            .HasDatabaseName(EmployeeDateIndex);

        // Covering for the dashboards' grouped counts by date and status (spec §4.4 HR dashboard), so a 30-day company
        // trend reads this index alone.
        builder.HasIndex(d => new { d.AttendanceDate, d.Status })
            .IncludeProperties(d => new { d.EmployeeId, d.LateInMinutes, d.HasAnomaly, d.IsDeleted })
            .HasDatabaseName(DateStatusIndex);
    }
}
