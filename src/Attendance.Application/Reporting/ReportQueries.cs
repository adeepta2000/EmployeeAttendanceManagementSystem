using Attendance.Application.Common.Messaging;
using Attendance.Application.Scheduling;
using Attendance.Domain.Processing;
using Attendance.Domain.Reporting;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Reporting;

/// <summary>A report's filters. The same record drives the on-screen page and the Excel and PDF exports (FR-9.7).</summary>
public interface IReportQuery
{
    ReportKind Report { get; }
}

/// <summary>Paging of the on-screen report; exports take every row.</summary>
public interface IPagedReportQuery : IReportQuery
{
    int Page { get; }

    int PageSize { get; }
}

public static class ReportLimits
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 500;
    public const int MaxPage = 10_000;

    /// <summary>The register lists every employee-day: a month of the whole company is ~60,000 rows.</summary>
    public const int RegisterMaxDays = 31;

    public const int LateEarlyMaxDays = 92;

    public const int AbsenteeismMaxDays = 366;
}

/// <summary>FR-9.1: every processed employee-day of the dates, by date then employee code.</summary>
/// <param name="DepartmentId">PublicId of a department: its own employees.</param>
/// <param name="Status">Only days with this status.</param>
public sealed record DailyRegisterReportQuery(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? DepartmentId = null,
    AttendanceStatus? Status = null,
    int Page = 1,
    int PageSize = ReportLimits.DefaultPageSize)
    : IQuery<Result<DailyRegisterReportDto>>, IPagedReportQuery
{
    public ReportKind Report => ReportKind.DailyRegister;
}

/// <summary>FR-9.2: employees down the rows (everyone employed in the month), days across, totals at the end.</summary>
public sealed record MusterRollReportQuery(
    int Year,
    int Month,
    Guid? DepartmentId = null,
    int Page = 1,
    int PageSize = ReportLimits.DefaultPageSize)
    : IQuery<Result<MusterRollReportDto>>, IPagedReportQuery
{
    public ReportKind Report => ReportKind.MusterRoll;
}

/// <summary>FR-9.3: per employee with OT in the month, the minutes by day type with the multiplier applied.</summary>
public sealed record OvertimeSummaryReportQuery(
    int Year,
    int Month,
    Guid? DepartmentId = null,
    int Page = 1,
    int PageSize = ReportLimits.DefaultPageSize)
    : IQuery<Result<OvertimeSummaryReportDto>>, IPagedReportQuery
{
    public ReportKind Report => ReportKind.OvertimeSummary;
}

/// <summary>FR-9.4: the processed days with a late arrival or an early departure, by date then employee code.</summary>
public sealed record LateEarlyReportQuery(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? DepartmentId = null,
    LateEarlyKind Kind = LateEarlyKind.Both,
    int Page = 1,
    int PageSize = ReportLimits.DefaultPageSize)
    : IQuery<Result<LateEarlyReportDto>>, IPagedReportQuery
{
    public ReportKind Report => ReportKind.LateEarly;
}

/// <summary>FR-9.5: per employee and leave type, the year's balance and every application against it, with a running balance.</summary>
/// <param name="EmployeeId">PublicId of one employee in scope; null for everyone with a balance or application in the year.</param>
public sealed record LeaveLedgerReportQuery(
    int Year,
    Guid? EmployeeId = null,
    Guid? DepartmentId = null,
    int Page = 1,
    int PageSize = ReportLimits.DefaultPageSize)
    : IQuery<Result<LeaveLedgerReportDto>>, IPagedReportQuery
{
    public ReportKind Report => ReportKind.LeaveLedger;
}

/// <summary>FR-9.6: per department and month, how much scheduled work was lost to absence.</summary>
public sealed record AbsenteeismReportQuery(DateOnly FromDate, DateOnly ToDate, Guid? DepartmentId = null)
    : IQuery<Result<AbsenteeismReportDto>>, IReportQuery
{
    public ReportKind Report => ReportKind.Absenteeism;
}

public static class ReportErrors
{
    public static readonly Error DepartmentNotFound = new(
        "report.department_not_found", "The department was not found.", ErrorType.Validation);

    /// <summary>Also returned for an employee outside the caller's scope (FR-8.3).</summary>
    public static readonly Error EmployeeNotFound = new(
        "report.employee_not_found", "The employee was not found.", ErrorType.NotFound);

    public static readonly Error ExportNotFound = new(
        "report.export_not_found", "The export was not found.", ErrorType.NotFound);

    public static readonly Error ExportNotReady = new(
        "report.export_not_ready", "The export isn't ready to download.", ErrorType.Conflict);
}

internal static class ReportRules
{
    public static void Paging<T>(AbstractValidator<T> validator)
        where T : IPagedReportQuery
    {
        validator.RuleFor(q => q.Page).InclusiveBetween(1, ReportLimits.MaxPage);
        validator.RuleFor(q => q.PageSize).InclusiveBetween(1, ReportLimits.MaxPageSize);
    }

    public static IRuleBuilderOptions<T, DateOnly> MustEndWithin<T>(
        this IRuleBuilder<T, DateOnly> rule, Func<T, DateOnly> from, int maxDays) =>
        rule.Must((query, to) => to >= from(query) && to.DayNumber - from(query).DayNumber < maxDays)
            .WithMessage($"The range must end on or after its first date and cover at most {maxDays} days.");
}

internal sealed class DailyRegisterReportQueryValidator : AbstractValidator<DailyRegisterReportQuery>
{
    public DailyRegisterReportQueryValidator()
    {
        RuleFor(q => q.FromDate).MustBeScheduleDate();
        RuleFor(q => q.ToDate).MustBeScheduleDate().MustEndWithin(q => q.FromDate, ReportLimits.RegisterMaxDays);
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        RuleFor(q => q.Status).IsInEnum();
        ReportRules.Paging(this);
    }
}

internal sealed class MusterRollReportQueryValidator : AbstractValidator<MusterRollReportQuery>
{
    public MusterRollReportQueryValidator()
    {
        RuleFor(q => q.Year).InclusiveBetween(2000, 2099);
        RuleFor(q => q.Month).InclusiveBetween(1, 12);
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        ReportRules.Paging(this);
    }
}

internal sealed class OvertimeSummaryReportQueryValidator : AbstractValidator<OvertimeSummaryReportQuery>
{
    public OvertimeSummaryReportQueryValidator()
    {
        RuleFor(q => q.Year).InclusiveBetween(2000, 2099);
        RuleFor(q => q.Month).InclusiveBetween(1, 12);
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        ReportRules.Paging(this);
    }
}

internal sealed class LateEarlyReportQueryValidator : AbstractValidator<LateEarlyReportQuery>
{
    public LateEarlyReportQueryValidator()
    {
        RuleFor(q => q.FromDate).MustBeScheduleDate();
        RuleFor(q => q.ToDate).MustBeScheduleDate().MustEndWithin(q => q.FromDate, ReportLimits.LateEarlyMaxDays);
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        RuleFor(q => q.Kind).IsInEnum();
        ReportRules.Paging(this);
    }
}

internal sealed class LeaveLedgerReportQueryValidator : AbstractValidator<LeaveLedgerReportQuery>
{
    public LeaveLedgerReportQueryValidator()
    {
        RuleFor(q => q.Year).InclusiveBetween(2000, 2099);
        RuleFor(q => q.EmployeeId).NotEqual(Guid.Empty);
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
        ReportRules.Paging(this);
    }
}

internal sealed class AbsenteeismReportQueryValidator : AbstractValidator<AbsenteeismReportQuery>
{
    public AbsenteeismReportQueryValidator()
    {
        RuleFor(q => q.FromDate).MustBeScheduleDate();
        RuleFor(q => q.ToDate).MustBeScheduleDate().MustEndWithin(q => q.FromDate, ReportLimits.AbsenteeismMaxDays);
        RuleFor(q => q.DepartmentId).NotEqual(Guid.Empty);
    }
}
