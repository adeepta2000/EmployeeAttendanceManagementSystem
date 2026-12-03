using Attendance.Domain.Capture;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Attendance.Infrastructure.Persistence.Configurations.Capture;

internal sealed class PunchLogConfiguration : IEntityTypeConfiguration<PunchLog>
{
    /// <summary>Spec §3.2 index for a day's punches of one employee.</summary>
    public const string EmployeeTimeIndex = "IX_PunchLogs_Employee_Time";

    /// <summary>Spec §3.2 filtered unique index that makes device imports idempotent (FR-3.3).</summary>
    public const string ExternalRefIndex = "IX_PunchLogs_Employee_ExternalRef";

    /// <summary>
    /// The trigger that refuses every UPDATE and DELETE on the table (FR-3.4, BR-10). It is created by the
    /// <c>AddPunchCaptureAndRegularizations</c> migration; declaring it here tells EF Core not to use a bare
    /// OUTPUT clause on inserts, which SQL Server forbids on a table with triggers.
    /// </summary>
    public const string ImmutableTrigger = "TR_PunchLogs_Immutable";

    /// <summary>The error number the trigger raises, so callers and tests can recognise it.</summary>
    public const int ImmutableErrorNumber = 51010;

    public void Configure(EntityTypeBuilder<PunchLog> builder)
    {
        builder.ToTable("PunchLogs", table => table.HasTrigger(ImmutableTrigger));

        builder.Property(p => p.DeviceId).HasMaxLength(PunchLog.DeviceIdMaxLength);
        builder.Property(p => p.IpAddress).HasMaxLength(PunchLog.IpAddressMaxLength);
        builder.Property(p => p.ExternalRef).HasMaxLength(PunchLog.ExternalRefMaxLength);
        builder.Property(p => p.Latitude).HasPrecision(9, 6);
        builder.Property(p => p.Longitude).HasPrecision(9, 6);

        builder.HasOne(p => p.Employee)
            .WithMany()
            .HasForeignKey(p => p.EmployeeId);

        // Also serves the EmployeeId foreign key.
        builder.HasIndex(p => new { p.EmployeeId, p.PunchTimeLocal }).HasDatabaseName(EmployeeTimeIndex);

        builder.HasIndex(p => new { p.EmployeeId, p.ExternalRef })
            .IsUnique()
            .HasFilter("[ExternalRef] IS NOT NULL")
            .HasDatabaseName(ExternalRefIndex);

        // The dashboards' "today" across the company: every punch in a time range without a per-employee seek.
        builder.HasIndex(p => p.PunchTimeLocal)
            .IncludeProperties(p => new { p.EmployeeId, p.PunchType })
            .HasDatabaseName(TimeIndex);
    }

    public const string TimeIndex = "IX_PunchLogs_PunchTimeLocal";
}
