using Attendance.Application.Auditing;
using Attendance.Application.Capture.Abstractions;
using Attendance.Application.Dashboards;
using Attendance.Application.Common.Auditing;
using Attendance.Application.Common.Files;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Identity.Abstractions;
using Attendance.Application.Identity.Admin;
using Attendance.Application.Leave.Abstractions;
using Attendance.Application.Notifications;
using Attendance.Application.Notifications.Outbox;
using Attendance.Application.Organization.Abstractions;
using Attendance.Application.Overtime.Abstractions;
using Attendance.Application.Periods;
using Attendance.Application.Processing.Abstractions;
using Attendance.Application.Reporting.Abstractions;
using Attendance.Application.Reporting.Exports;
using Attendance.Application.Scheduling.Abstractions;
using Attendance.Application.Settings;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Domain.Scheduling;
using Attendance.Infrastructure.Background;
using Attendance.Infrastructure.Email;
using Attendance.Infrastructure.Files;
using Attendance.Infrastructure.Identity;
using Attendance.Infrastructure.Jobs;
using Attendance.Infrastructure.Periods;
using Attendance.Infrastructure.Persistence;
using Attendance.Infrastructure.Persistence.Auditing;
using Attendance.Infrastructure.Persistence.Interceptors;
using Attendance.Infrastructure.Persistence.Repositories;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Infrastructure.Persistence.Seeding.Demo;
using Attendance.Infrastructure.Reporting;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Attendance.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Health-check tag for the checks behind <c>/health/ready</c>.</summary>
    public const string ReadinessTag = "ready";

    /// <summary>
    /// Registers persistence, repositories and the identity services. The host must also register an
    /// <c>ICurrentUser</c> implementation and bind <c>AuthOptions</c> and <c>JwtOptions</c>.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Attendance")
            ?? throw new InvalidOperationException("Connection string 'Attendance' is not configured.");

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<OutboxInterceptor>();
        services.AddScoped<AuditTrailInterceptor>();
        services.AddScoped<AuditableEntityInterceptor>();

        // In this order: the outbox and audit interceptors add rows (OutboxMessages, AuditLogs) that the last one then
        // stamps with the audit columns, and the audit trail sees a soft delete before it becomes an update.
        services.AddDbContext<AttendanceDbContext>((serviceProvider, options) => options
            .UseSqlServer(connectionString)
            .AddInterceptors(
                serviceProvider.GetRequiredService<OutboxInterceptor>(),
                serviceProvider.GetRequiredService<AuditTrailInterceptor>(),
                serviceProvider.GetRequiredService<AuditableEntityInterceptor>()));

        services.AddOptions<DatabaseOptions>().Bind(configuration.GetSection(DatabaseOptions.SectionName));
        services.AddScoped<DatabaseInitializer>();
        services.AddScoped<IdentitySeeder>();
        services.AddOptions<OvertimeDefaultsOptions>()
            .Bind(configuration.GetSection(OvertimeDefaultsOptions.SectionName))
            .Validate(o => o.IsValid, OvertimeDefaultsOptions.ValidationMessage)
            .ValidateOnStart();
        services.AddScoped<OvertimeRuleSeeder>();

        services.AddOptions<DemoDataOptions>()
            .Bind(configuration.GetSection(DemoDataOptions.SectionName))
            .Validate(o => o.IsValid, DemoDataOptions.ValidationMessage);
        services.AddScoped<DemoDataSeeder>();

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddSingleton<IDeadlockDetector, SqlServerDeadlockDetector>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();
        services.AddScoped<IUserContextService, UserContextService>();
        services.AddScoped<IUserAccessLookup, UserAccessLookup>();
        services.AddScoped<IAccessSessionCheck, AccessSessionCheck>();
        services.AddScoped<IIdentityAdminRepository, IdentityAdminRepository>();
        services.AddScoped<IAppSettingRepository, AppSettingRepository>();

        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .Validate(o => o.IsValid, EmailOptions.ValidationMessage)
            .ValidateOnStart();
        services.AddSingleton<IEmailSender, PickupDirectoryEmailSender>();
        switch (configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>()?.NotificationTransport)
        {
            case NotificationTransport.Smtp:
                services.AddSingleton<INotificationSender, SmtpNotificationSender>();
                break;
            case NotificationTransport.Pickup:
                services.AddSingleton<INotificationSender, PickupNotificationSender>();
                break;
            default:
                services.AddSingleton<INotificationSender, LoggingNotificationSender>();
                break;
        }

        services.AddSingleton<BackgroundWorkQueue>();
        services.AddSingleton<IBackgroundWorkQueue>(provider => provider.GetRequiredService<BackgroundWorkQueue>());
        services.AddHostedService<BackgroundWorkService>();

        services.AddScoped<IDepartmentRepository, DepartmentRepository>();
        services.AddScoped<IMasterDataRepository<Designation>, MasterDataRepository<Designation>>();
        services.AddScoped<IMasterDataRepository<WorkLocation>, MasterDataRepository<WorkLocation>>();
        services.AddScoped<IEmployeeRepository, EmployeeRepository>();
        services.AddSingleton<ISpreadsheetReader, ClosedXmlSpreadsheetReader>();

        services.AddScoped<IMasterDataRepository<Shift>, MasterDataRepository<Shift>>();
        services.AddScoped<IWeeklyOffPatternRepository, WeeklyOffPatternRepository>();
        services.AddScoped<IRosterRepository, RosterRepository>();
        services.AddScoped<IHolidayRepository, HolidayRepository>();
        services.AddScoped<ICalendarRepository, CalendarRepository>();

        services.AddScoped<IPunchLogRepository, PunchLogRepository>();
        services.AddScoped<IRegularizationRepository, RegularizationRepository>();

        services.AddScoped<IAttendanceProcessingRepository, AttendanceProcessingRepository>();
        services.AddScoped<IProcessingRunRepository, ProcessingRunRepository>();
        services.AddScoped<IAttendanceDailyRepository, AttendanceDailyRepository>();
        services.AddScoped<IAttendancePeriodLocks, AttendancePeriodLocks>();
        services.AddScoped<IAttendancePeriodRepository, AttendancePeriodRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IAuditLogReader, AuditLogReader>();
        services.AddScoped<IDashboardRepository, DashboardRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<INotificationOutboxStore, NotificationOutboxStore>();
        services.AddScoped<INotificationDirectory, NotificationDirectory>();

        services.AddScoped<IMasterDataRepository<LeaveType>, MasterDataRepository<LeaveType>>();
        services.AddScoped<ILeaveBalanceRepository, LeaveBalanceRepository>();
        services.AddScoped<ILeaveApplicationRepository, LeaveApplicationRepository>();
        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .Validate(o => o.IsValid, StorageOptions.ValidationMessage)
            .ValidateOnStart();
        services.AddSingleton<IFileStore, LocalFileStore>();

        services.AddScoped<IOvertimeRuleRepository, OvertimeRuleRepository>();
        services.AddScoped<IOvertimeAuthorizationRepository, OvertimeAuthorizationRepository>();
        services.AddScoped<IOvertimeRecordRepository, OvertimeRecordRepository>();

        services.AddOptions<ReportExportOptions>()
            .Bind(configuration.GetSection(ReportExportOptions.SectionName))
            .Validate(o => o.IsValid, ReportExportOptions.ValidationMessage)
            .ValidateOnStart();
        services.AddScoped<IReportRepository, ReportRepository>();
        services.AddScoped<IReportExportRepository, ReportExportRepository>();
        services.AddSingleton<IReportRenderer, ExcelReportRenderer>();
        services.AddSingleton<IReportRenderer, PdfReportRenderer>();
        services.AddBackgroundJobs(configuration, connectionString);

        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddSingleton<IRefreshTokenGenerator, RefreshTokenGenerator>();
        services.AddSingleton<IPasswordResetTokenGenerator, PasswordResetTokenGenerator>();

        services.AddHealthChecks().AddDbContextCheck<AttendanceDbContext>("database", tags: [ReadinessTag]);

        return services;
    }

    /// <summary>
    /// Hangfire with SQL Server storage in the application database (its own <c>HangFire</c> schema, which
    /// Hangfire creates and upgrades itself, outside the EF migrations), a server and the nightly processing
    /// job. With <c>Jobs:Enabled</c> false, processing requests run on the in-memory background queue instead.
    /// </summary>
    private static void AddBackgroundJobs(this IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        var section = configuration.GetSection(JobsOptions.SectionName);
        services.AddOptions<JobsOptions>()
            .Bind(section)
            .Validate(o => o.IsValid, JobsOptions.ValidationMessage)
            .ValidateOnStart();

        var jobs = section.Get<JobsOptions>() ?? new JobsOptions();
        if (!jobs.Enabled)
        {
            services.AddScoped<IAttendanceProcessingQueue, InMemoryAttendanceProcessingQueue>();
            services.AddScoped<IReportExportQueue, InMemoryReportExportQueue>();
            services.AddSingleton<IOutboxSignal, InMemoryOutboxSignal>();
            return;
        }

        services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(() => new SqlConnection(connectionString), new SqlServerStorageOptions
            {
                SchemaName = "HangFire",
                PrepareSchemaIfNecessary = true,
            }));
        services.AddHangfireServer(options => options.WorkerCount = jobs.WorkerCount);
        services.AddScoped<IAttendanceProcessingQueue, HangfireAttendanceProcessingQueue>();
        services.AddScoped<IReportExportQueue, HangfireReportExportQueue>();
        services.AddHostedService<NightlyProcessingRegistration>();
        services.AddSingleton<IOutboxSignal, HangfireOutboxSignal>();
        services.AddHostedService<NotificationOutboxRegistration>();
    }
}
