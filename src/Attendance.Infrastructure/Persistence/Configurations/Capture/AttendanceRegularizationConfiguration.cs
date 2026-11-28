using Attendance.Domain.Capture;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Attendance.Infrastructure.Persistence.Configurations.Capture;

internal sealed class AttendanceRegularizationConfiguration : IEntityTypeConfiguration<AttendanceRegularization>
{
    /// <summary>An employee's requests by date, for the request list and for processing.</summary>
    public const string EmployeeDateIndex = "IX_AttendanceRegularizations_Employee_Date";

    /// <summary>At most one pending request per employee and date.</summary>
    public const string PendingIndex = "UX_AttendanceRegularizations_Employee_Date_Pending";

    public void Configure(EntityTypeBuilder<AttendanceRegularization> builder)
    {
        builder.ToTable("AttendanceRegularizations", table =>
        {
            table.HasCheckConstraint(
                "CK_AttendanceRegularizations_RequestedTimes",
                "[RequestedInLocal] IS NOT NULL OR [RequestedOutLocal] IS NOT NULL");
            table.HasCheckConstraint(
                "CK_AttendanceRegularizations_Decision",
                $"CASE WHEN [Status] IN ({(byte)RegularizationStatus.Approved}, {(byte)RegularizationStatus.Rejected}) THEN 1 ELSE 0 END "
                + "= CASE WHEN [ApproverId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL THEN 1 ELSE 0 END");
        });

        builder.Property(r => r.Reason).HasMaxLength(AttendanceRegularization.ReasonMaxLength);
        builder.Property(r => r.ApproverComment).HasMaxLength(AttendanceRegularization.CommentMaxLength);
        builder.Property(r => r.AttachmentPath).HasMaxLength(AttendanceRegularization.AttachmentPathMaxLength);

        // A decision and a cancellation racing each other: the second save finds the status changed and fails
        // with a concurrency conflict (409) rather than overwriting the first.
        builder.Property(r => r.Status).IsConcurrencyToken();

        builder.HasOne(r => r.Employee)
            .WithMany()
            .HasForeignKey(r => r.EmployeeId);

        builder.HasOne(r => r.Approver)
            .WithMany()
            .HasForeignKey(r => r.ApproverId);

        // Named overloads: two indexes on the same columns, one of them filtered.
        builder.HasIndex(r => new { r.EmployeeId, r.AttendanceDate }, EmployeeDateIndex);

        builder.HasIndex(r => new { r.EmployeeId, r.AttendanceDate }, PendingIndex)
            .IsUnique()
            .HasFilter($"[Status] = {(byte)RegularizationStatus.Pending} AND [IsDeleted] = 0");
    }
}
