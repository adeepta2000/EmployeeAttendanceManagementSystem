using Attendance.Domain.Overtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Attendance.Infrastructure.Persistence.Configurations.Overtime;

// Multipliers are DECIMAL(4,2) as in spec §3.2: 1.50, 2.00, 2.50, up to 99.99.

internal sealed class OvertimeRuleConfiguration : IEntityTypeConfiguration<OvertimeRule>
{
    /// <summary>Finding the rules of a department (or the company defaults) and day type by date.</summary>
    public const string ScopeIndex = "IX_OvertimeRules_Department_DayType_From";

    public void Configure(EntityTypeBuilder<OvertimeRule> builder)
    {
        builder.ToTable("OvertimeRules", table =>
        {
            table.HasCheckConstraint("CK_OvertimeRules_Multiplier", "[Multiplier] > 0");
            table.HasCheckConstraint(
                "CK_OvertimeRules_Minutes",
                "[MinimumMinutes] >= 0 AND [RoundingMinutes] >= 0 "
                + "AND ([DailyCapMinutes] IS NULL OR [DailyCapMinutes] > 0) AND ([MonthlyCapMinutes] IS NULL OR [MonthlyCapMinutes] > 0)");
            table.HasCheckConstraint("CK_OvertimeRules_Effective", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
        });

        builder.Property(r => r.Name).HasMaxLength(OvertimeRule.NameMaxLength);
        builder.Property(r => r.Multiplier).HasPrecision(4, 2);

        builder.HasOne(r => r.Department)
            .WithMany()
            .HasForeignKey(r => r.DepartmentId);

        // Also serves the DepartmentId foreign key.
        builder.HasIndex(r => new { r.DepartmentId, r.DayType, r.EffectiveFrom }).HasDatabaseName(ScopeIndex);
    }
}

internal sealed class OvertimeAuthorizationConfiguration : IEntityTypeConfiguration<OvertimeAuthorization>
{
    /// <summary>An employee's authorizations by date, for lists and for processing.</summary>
    public const string EmployeeDateIndex = "IX_OvertimeAuthorizations_Employee_Date";

    /// <summary>At most one authorization in force per employee and date.</summary>
    public const string AuthorizedIndex = "UX_OvertimeAuthorizations_Employee_Date_Authorized";

    public void Configure(EntityTypeBuilder<OvertimeAuthorization> builder)
    {
        builder.ToTable("OvertimeAuthorizations", table =>
        {
            table.HasCheckConstraint("CK_OvertimeAuthorizations_Minutes", $"[AuthorizedMinutes] BETWEEN 1 AND {OvertimeAuthorization.MaxMinutes}");
            table.HasCheckConstraint("CK_OvertimeAuthorizations_NotSelf", "[RequestedById] <> [EmployeeId]");
            table.HasCheckConstraint(
                "CK_OvertimeAuthorizations_Cancelled",
                $"CASE WHEN [Status] = {(byte)OvertimeAuthorizationStatus.Cancelled} THEN 1 ELSE 0 END "
                + "= CASE WHEN [CancelledById] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL THEN 1 ELSE 0 END");
        });

        builder.Property(a => a.Reason).HasMaxLength(OvertimeAuthorization.ReasonMaxLength);

        // A change and a cancellation racing each other: the second save fails with a 409.
        builder.Property(a => a.Status).IsConcurrencyToken();

        builder.HasOne(a => a.Employee).WithMany().HasForeignKey(a => a.EmployeeId);
        builder.HasOne(a => a.RequestedBy).WithMany().HasForeignKey(a => a.RequestedById);
        builder.HasOne(a => a.CancelledBy).WithMany().HasForeignKey(a => a.CancelledById);

        builder.HasIndex(a => new { a.EmployeeId, a.AuthorizationDate }, EmployeeDateIndex);
        builder.HasIndex(a => new { a.EmployeeId, a.AuthorizationDate }, AuthorizedIndex)
            .IsUnique()
            .HasFilter($"[Status] = {(byte)OvertimeAuthorizationStatus.Authorized} AND [IsDeleted] = 0");
    }
}

internal sealed class OvertimeRecordConfiguration : IEntityTypeConfiguration<OvertimeRecord>
{
    /// <summary>Spec §3.2 idempotency key: one record per employee and date, live or removed.</summary>
    public const string EmployeeDateIndex = "UX_OvertimeRecords_Employee_Date";

    /// <summary>AttendanceDaily 1:1 OvertimeRecord (spec §3.3).</summary>
    public const string DailyIndex = "UX_OvertimeRecords_AttendanceDaily";

    /// <summary>The approval queues and the payroll export read records by date and status.</summary>
    public const string DateStatusIndex = "IX_OvertimeRecords_Date_Status";

    public void Configure(EntityTypeBuilder<OvertimeRecord> builder)
    {
        builder.ToTable("OvertimeRecords", table =>
        {
            // BR-05: OT comes only from punches, so what counts never exceeds what the punches show.
            table.HasCheckConstraint(
                "CK_OvertimeRecords_Minutes",
                "[RawOtMinutes] > 0 AND [PunchedOtMinutes] >= [RawOtMinutes] AND [EquivalentMinutes] >= 0 "
                + "AND ([AuthorizedMinutes] IS NULL OR [AuthorizedMinutes] >= 0) "
                + "AND ([ApprovedOtMinutes] IS NULL OR [ApprovedOtMinutes] >= 0)");
            table.HasCheckConstraint("CK_OvertimeRecords_Multiplier", "[AppliedMultiplier] > 0");
            table.HasCheckConstraint(
                "CK_OvertimeRecords_Decision",
                $"CASE WHEN [Status] IN ({(byte)OvertimeRecordStatus.Approved}, {(byte)OvertimeRecordStatus.Rejected}) THEN 1 ELSE 0 END "
                + "= CASE WHEN [ApproverId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL THEN 1 ELSE 0 END");

            // BR-07: a cap is overridden only with a reason, and only on a record above a cap.
            table.HasCheckConstraint(
                "CK_OvertimeRecords_Override",
                "([CapOverriddenAtUtc] IS NULL AND [CapOverriddenById] IS NULL AND [OverrideReason] IS NULL) "
                + "OR ([CapOverriddenAtUtc] IS NOT NULL AND [CapOverriddenById] IS NOT NULL AND [OverrideReason] IS NOT NULL "
                + "AND ([ExceedsDailyCap] = 1 OR [ExceedsMonthlyCap] = 1))");
        });

        builder.Property(r => r.AppliedMultiplier).HasPrecision(4, 2);
        builder.Property(r => r.ApproverComment).HasMaxLength(OvertimeRecord.CommentMaxLength);
        builder.Property(r => r.OverrideReason).HasMaxLength(OvertimeRecord.OverrideReasonMaxLength);

        // Processing, a decision and an override may race on the same record: the later save fails with a
        // concurrency conflict (processing retries its batch; a request gets a 409) rather than overwriting.
        builder.Property(r => r.Status).IsConcurrencyToken();
        builder.Property(r => r.RawOtMinutes).IsConcurrencyToken();
        builder.Property(r => r.CapOverriddenAtUtc).IsConcurrencyToken();

        builder.Ignore(r => r.ExceedsCap);
        builder.Ignore(r => r.IsCapOverridden);
        builder.Ignore(r => r.IsPayrollReady);
        builder.Ignore(r => r.CountsTowardsMonthlyCap);

        builder.HasOne(r => r.Employee).WithMany().HasForeignKey(r => r.EmployeeId);
        builder.HasOne(r => r.AttendanceDaily).WithMany().HasForeignKey(r => r.AttendanceDailyId);
        builder.HasOne(r => r.OvertimeRule).WithMany().HasForeignKey(r => r.OvertimeRuleId);
        builder.HasOne(r => r.Approver).WithMany().HasForeignKey(r => r.ApproverId);
        builder.HasOne(r => r.CapOverriddenBy).WithMany().HasForeignKey(r => r.CapOverriddenById);

        // Neither unique index is filtered on IsDeleted: a removed record is restored, not duplicated.
        builder.HasIndex(r => new { r.EmployeeId, r.AttendanceDate }).IsUnique().HasDatabaseName(EmployeeDateIndex);
        builder.HasIndex(r => r.AttendanceDailyId).IsUnique().HasDatabaseName(DailyIndex);
        // Covering for the dashboards' "needs attention" counts (pending, unreleased cap breaches) over recent months.
        builder.HasIndex(r => new { r.AttendanceDate, r.Status })
            .IncludeProperties(r => new { r.EmployeeId, r.ExceedsDailyCap, r.ExceedsMonthlyCap, r.CapOverriddenAtUtc, r.IsDeleted })
            .HasDatabaseName(DateStatusIndex);
        builder.HasIndex(r => r.OvertimeRuleId);
    }
}
