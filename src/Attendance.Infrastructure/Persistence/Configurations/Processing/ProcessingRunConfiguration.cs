using Attendance.Domain.Processing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Attendance.Infrastructure.Persistence.Configurations.Processing;

internal sealed class ProcessingRunConfiguration : IEntityTypeConfiguration<ProcessingRun>
{
    /// <summary>A requester's runs, newest first (the run list of screen 21).</summary>
    public const string RequesterIndex = "IX_ProcessingRuns_RequestedBy_QueuedAt";

    public void Configure(EntityTypeBuilder<ProcessingRun> builder)
    {
        builder.ToTable("ProcessingRuns", table => table.HasCheckConstraint(
            "CK_ProcessingRuns_Range", "[ToDate] >= [FromDate]"));

        builder.Property(r => r.JobId).HasMaxLength(ProcessingRun.JobIdMaxLength);

        builder.HasOne(r => r.Department).WithMany().HasForeignKey(r => r.DepartmentId);
        builder.HasOne(r => r.Employee).WithMany().HasForeignKey(r => r.EmployeeId);
        builder.HasOne(r => r.RequestedByUser).WithMany().HasForeignKey(r => r.RequestedByUserId);

        builder.HasIndex(r => new { r.RequestedByUserId, r.QueuedAtUtc }).HasDatabaseName(RequesterIndex);
        builder.HasIndex(r => r.QueuedAtUtc);
    }
}
