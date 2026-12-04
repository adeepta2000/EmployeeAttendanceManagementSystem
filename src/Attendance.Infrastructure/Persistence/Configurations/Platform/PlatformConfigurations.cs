using Attendance.Domain.Auditing;
using Attendance.Domain.Notifications;
using Attendance.Domain.Periods;
using Attendance.Domain.Reporting;
using Attendance.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Attendance.Infrastructure.Persistence.Configurations.Platform;

internal sealed class AttendancePeriodConfiguration : IEntityTypeConfiguration<AttendancePeriod>
{
    /// <summary>One row per month: a concurrent first lock of the same month loses here.</summary>
    public const string MonthIndex = "UX_AttendancePeriods_Year_Month";

    public void Configure(EntityTypeBuilder<AttendancePeriod> builder)
    {
        builder.ToTable("AttendancePeriods", table =>
        {
            table.HasCheckConstraint("CK_AttendancePeriods_Month", "[Month] BETWEEN 1 AND 12");
            table.HasCheckConstraint("CK_AttendancePeriods_Locked", "[Status] <> 3 OR ([LockedById] IS NOT NULL AND [LockedAtUtc] IS NOT NULL)");
        });

        builder.Property(p => p.UnlockReason).HasMaxLength(AttendancePeriod.UnlockReasonMaxLength);

        // Two HR officers acting on the same month at once: the second save is a 409, not a silent overwrite.
        builder.Property(p => p.Status).IsConcurrencyToken();

        builder.HasOne(p => p.LockedBy).WithMany().HasForeignKey(p => p.LockedById);
        builder.HasOne(p => p.UnlockedBy).WithMany().HasForeignKey(p => p.UnlockedById);

        builder.HasIndex(p => new { p.Year, p.Month }).IsUnique().HasDatabaseName(MonthIndex);
    }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    /// <summary>
    /// Refuses every UPDATE and DELETE (FR-12.2), created by the <c>AddPeriodLockReportsAndExports</c> migration.
    /// Declared so EF Core doesn't use a bare OUTPUT clause on inserts, which SQL Server forbids with a trigger.
    /// </summary>
    public const string ImmutableTrigger = "TR_AuditLogs_Immutable";

    public const int ImmutableErrorNumber = 51020;

    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs", table => table.HasTrigger(ImmutableTrigger));

        builder.Property(a => a.EntityName).HasMaxLength(AuditLog.EntityNameMaxLength);
        builder.Property(a => a.EntityId).HasMaxLength(AuditLog.EntityIdMaxLength);
        builder.Property(a => a.Action).HasMaxLength(AuditLog.ActionMaxLength);
        builder.Property(a => a.UserId).HasMaxLength(AuditLog.UserIdMaxLength);
        builder.Property(a => a.UserName).HasMaxLength(AuditLog.UserNameMaxLength);
        builder.Property(a => a.IpAddress).HasMaxLength(AuditLog.IpAddressMaxLength);
        builder.Property(a => a.CorrelationId).HasMaxLength(AuditLog.CorrelationIdMaxLength);

        // A record's history, newest first; everything in a period; what one person did (the audit read API).
        builder.HasIndex(a => new { a.EntityName, a.EntityId, a.TimestampUtc });
        builder.HasIndex(a => a.TimestampUtc);
        builder.HasIndex(a => new { a.UserId, a.TimestampUtc });
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");

        builder.Property(n => n.Title).HasMaxLength(Notification.TitleMaxLength);
        builder.Property(n => n.Body).HasMaxLength(Notification.BodyMaxLength);
        builder.Property(n => n.LinkUrl).HasMaxLength(Notification.LinkUrlMaxLength);
        builder.Property(n => n.EmailError).HasMaxLength(Notification.EmailErrorMaxLength);

        // Rows written before email delivery existed were in-app only.
        builder.Property(n => n.EmailStatus).HasDefaultValue(NotificationEmailStatus.NotRequested).HasSentinel(default(NotificationEmailStatus));

        // Two readers delivering the same email at once: the second save is a conflict, not a second "sent".
        builder.Property(n => n.EmailStatus).IsConcurrencyToken();

        builder.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId);

        // A user's notification centre, unread first, newest first; also serves the UserId foreign key.
        builder.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAtUtc });

        // The email reader's queue: only the pending deliveries, oldest due first.
        builder.HasIndex(n => n.EmailNextAttemptAtUtc)
            .HasFilter($"[EmailStatus] = {(byte)NotificationEmailStatus.Pending}")
            .HasDatabaseName(EmailQueueIndex);
    }

    public const string EmailQueueIndex = "IX_Notifications_EmailQueue";
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public const string QueueIndex = "IX_OutboxMessages_Queue";

    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");

        builder.Property(m => m.Type).HasMaxLength(OutboxMessage.TypeMaxLength);
        builder.Property(m => m.CorrelationId).HasMaxLength(OutboxMessage.CorrelationIdMaxLength);
        builder.Property(m => m.LastError).HasMaxLength(OutboxMessage.LastErrorMaxLength);

        // Two readers taking the same message: the second save is a conflict, so no message is handled twice.
        builder.Property(m => m.Status).IsConcurrencyToken();

        // The reader's queue: only pending messages, in the order they were written.
        builder.HasIndex(m => new { m.NextAttemptAtUtc, m.Id })
            .HasFilter($"[Status] = {(byte)OutboxMessageStatus.Pending}")
            .HasDatabaseName(QueueIndex);
    }
}

internal sealed class ReportExportConfiguration : IEntityTypeConfiguration<ReportExport>
{
    public void Configure(EntityTypeBuilder<ReportExport> builder)
    {
        builder.ToTable("ReportExports");

        builder.Property(e => e.Parameters).HasMaxLength(ReportExport.ParametersMaxLength);
        builder.Property(e => e.FileName).HasMaxLength(ReportExport.FileNameMaxLength);
        builder.Property(e => e.FilePath).HasMaxLength(ReportExport.FilePathMaxLength);
        builder.Property(e => e.JobId).HasMaxLength(ReportExport.JobIdMaxLength);
        builder.Property(e => e.Failure).HasMaxLength(ReportExport.FailureMaxLength);

        builder.HasOne(e => e.RequestedByUser).WithMany().HasForeignKey(e => e.RequestedByUserId);

        builder.HasIndex(e => new { e.RequestedByUserId, e.RequestedAtUtc });
    }
}

internal sealed class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> builder)
    {
        builder.ToTable("AppSettings");

        builder.Property(s => s.Key).HasMaxLength(AppSetting.KeyMaxLength);
        builder.Property(s => s.Value).HasMaxLength(AppSetting.ValueMaxLength);
        builder.Property(s => s.Description).HasMaxLength(AppSetting.DescriptionMaxLength);

        // One row per key: two admins saving the same new key at once, the second save is a 409.
        builder.HasIndex(s => s.Key).IsUnique();
    }
}
