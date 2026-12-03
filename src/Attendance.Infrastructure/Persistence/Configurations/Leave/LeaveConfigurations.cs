using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Attendance.Infrastructure.Persistence.Configurations.Leave;

// Day counts are DECIMAL(5,2) as in spec §3.2: whole and half days, up to 999.99.

internal sealed class LeaveTypeConfiguration : IEntityTypeConfiguration<LeaveType>
{
    public void Configure(EntityTypeBuilder<LeaveType> builder)
    {
        builder.ToTable("LeaveTypes", table =>
        {
            table.HasCheckConstraint("CK_LeaveTypes_Days", "[AnnualEntitlementDays] >= 0 AND [MaxCarryForwardDays] >= 0 AND [NoticeDays] >= 0");
            table.HasCheckConstraint(
                "CK_LeaveTypes_DaysPerApplication",
                "[MinDaysPerApplication] IS NULL OR [MaxDaysPerApplication] IS NULL OR [MinDaysPerApplication] <= [MaxDaysPerApplication]");
        });

        builder.Property(t => t.Code).HasMaxLength(LeaveType.CodeMaxLength);
        builder.HasIndex(t => t.Code).IsUnique();
        builder.Property(t => t.Name).HasMaxLength(LeaveType.NameMaxLength);

        builder.Property(t => t.AnnualEntitlementDays).HasPrecision(5, 2);
        builder.Property(t => t.MaxCarryForwardDays).HasPrecision(5, 2);
        builder.Property(t => t.MinDaysPerApplication).HasPrecision(5, 2);
        builder.Property(t => t.MaxDaysPerApplication).HasPrecision(5, 2);
    }
}

internal sealed class LeaveBalanceConfiguration : IEntityTypeConfiguration<LeaveBalance>
{
    /// <summary>Spec §3.2: one balance per employee, leave type and year.</summary>
    public const string EmployeeTypeYearIndex = "UX_LeaveBalances_Employee_Type_Year";

    /// <summary>Spec §3.2's formula, computed by the database as well as by the entity.</summary>
    public const string AvailableDaysSql =
        "[OpeningDays] + [AccruedDays] + [CarriedForwardDays] + [AdjustmentDays] - [TakenDays] - [PendingDays]";

    public void Configure(EntityTypeBuilder<LeaveBalance> builder)
    {
        builder.ToTable("LeaveBalances", table =>
        {
            table.HasCheckConstraint(
                "CK_LeaveBalances_Days",
                "[OpeningDays] >= 0 AND [AccruedDays] >= 0 AND [CarriedForwardDays] >= 0 AND [TakenDays] >= 0 AND [PendingDays] >= 0");
        });

        builder.Property(b => b.OpeningDays).HasPrecision(5, 2);
        builder.Property(b => b.AccruedDays).HasPrecision(5, 2);
        builder.Property(b => b.CarriedForwardDays).HasPrecision(5, 2);
        builder.Property(b => b.TakenDays).HasPrecision(5, 2);
        builder.Property(b => b.PendingDays).HasPrecision(5, 2);
        builder.Property(b => b.AdjustmentDays).HasPrecision(5, 2);
        builder.Property(b => b.AvailableDays).HasPrecision(7, 2).HasComputedColumnSql(AvailableDaysSql, stored: true);

        // BR-13: two requests that read the same balance and both move days on it can't both save; the
        // second is retried against the figures the first left.
        builder.Property(b => b.PendingDays).IsConcurrencyToken();
        builder.Property(b => b.TakenDays).IsConcurrencyToken();

        builder.HasOne(b => b.Employee)
            .WithMany()
            .HasForeignKey(b => b.EmployeeId);

        builder.HasOne(b => b.LeaveType)
            .WithMany()
            .HasForeignKey(b => b.LeaveTypeId);

        // Also serves the EmployeeId foreign key.
        builder.HasIndex(b => new { b.EmployeeId, b.LeaveTypeId, b.Year })
            .IsUnique()
            .HasDatabaseName(EmployeeTypeYearIndex);
    }
}

internal sealed class LeaveApplicationConfiguration : IEntityTypeConfiguration<LeaveApplication>
{
    /// <summary>An employee's applications by date, for the overlap check and their history.</summary>
    public const string EmployeeDatesIndex = "IX_LeaveApplications_Employee_Dates";

    /// <summary>The approval inboxes: applications by status, oldest first day first.</summary>
    public const string StatusIndex = "IX_LeaveApplications_Status_FromDate";

    public void Configure(EntityTypeBuilder<LeaveApplication> builder)
    {
        builder.ToTable("LeaveApplications", table =>
        {
            table.HasCheckConstraint("CK_LeaveApplications_Dates", "[ToDate] >= [FromDate]");
            table.HasCheckConstraint("CK_LeaveApplications_TotalDays", "[TotalDays] > 0");
            table.HasCheckConstraint(
                "CK_LeaveApplications_Cancelled",
                $"CASE WHEN [Status] = {(byte)LeaveApplicationStatus.Cancelled} THEN 1 ELSE 0 END = CASE WHEN [CancelledAtUtc] IS NOT NULL THEN 1 ELSE 0 END");
        });

        builder.Property(a => a.TotalDays).HasPrecision(5, 2);
        builder.Property(a => a.Reason).HasMaxLength(LeaveApplication.ReasonMaxLength);
        builder.Property(a => a.AttachmentPath).HasMaxLength(LeaveApplication.AttachmentPathMaxLength);
        builder.Property(a => a.CancelReason).HasMaxLength(LeaveApplication.CommentMaxLength);

        // A decision racing a cancellation or another decision: the second save fails (409, or a retry).
        builder.Property(a => a.Status).IsConcurrencyToken();

        builder.HasOne(a => a.Employee)
            .WithMany()
            .HasForeignKey(a => a.EmployeeId);

        builder.HasOne(a => a.LeaveType)
            .WithMany()
            .HasForeignKey(a => a.LeaveTypeId);

        builder.HasMany(a => a.Days)
            .WithOne(d => d.LeaveApplication)
            .HasForeignKey(d => d.LeaveApplicationId);

        builder.HasMany(a => a.Approvals)
            .WithOne(a => a.LeaveApplication)
            .HasForeignKey(a => a.LeaveApplicationId);

        builder.Navigation(a => a.Days).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(a => a.Approvals).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(a => new { a.EmployeeId, a.FromDate, a.ToDate }).HasDatabaseName(EmployeeDatesIndex);
        // Covering for the pending-approval counts (dashboards) and the inboxes' status filters.
        builder.HasIndex(a => new { a.Status, a.FromDate })
            .IncludeProperties(a => new { a.EmployeeId, a.IsDeleted })
            .HasDatabaseName(StatusIndex);
    }
}

internal sealed class LeaveApplicationDayConfiguration : IEntityTypeConfiguration<LeaveApplicationDay>
{
    /// <summary>
    /// At most one live leave day per employee and date: two applications, of any leave types, can never take
    /// the same day, even when submitted at the same instant (FR-6.4, BR-13). Released days don't count.
    /// </summary>
    public const string EmployeeDateIndex = "UX_LeaveApplicationDays_Employee_Date";

    public void Configure(EntityTypeBuilder<LeaveApplicationDay> builder)
    {
        builder.ToTable("LeaveApplicationDays");

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(d => d.EmployeeId);

        builder.HasIndex(d => new { d.EmployeeId, d.LeaveDate })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName(EmployeeDateIndex);

        // Who is on leave on a date, across the company (the dashboards' "today").
        builder.HasIndex(d => d.LeaveDate)
            .IncludeProperties(d => new { d.EmployeeId, d.DayPortion, d.LeaveApplicationId })
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName(DateIndex);
    }

    public const string DateIndex = "IX_LeaveApplicationDays_LeaveDate";
}

internal sealed class LeaveApprovalConfiguration : IEntityTypeConfiguration<LeaveApproval>
{
    public void Configure(EntityTypeBuilder<LeaveApproval> builder)
    {
        builder.ToTable("LeaveApprovals");

        // Matches its application's soft-delete filter, so a decision never shows without its application.
        builder.HasQueryFilter(ModelBuilderConventions.SoftDeleteFilter, a => !a.LeaveApplication.IsDeleted);

        builder.Property(a => a.Comment).HasMaxLength(LeaveApplication.CommentMaxLength);

        builder.HasOne(a => a.Approver)
            .WithMany()
            .HasForeignKey(a => a.ApproverId);
    }
}
