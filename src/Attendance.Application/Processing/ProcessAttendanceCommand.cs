using Attendance.Application.Common.Messaging;
using Attendance.Application.Scheduling;
using Attendance.Domain.Processing;
using FluentValidation;

namespace Attendance.Application.Processing;

/// <summary>
/// Processes the employees' attendance for every date from <see cref="FromDate"/> to <see cref="ToDate"/>
/// (FR-4.1, spec §2.7) and stores one AttendanceDaily row per employee-date. Idempotent (FR-4.5): a row is
/// written only when its calculated values change, so running it twice leaves the second run with nothing to do.
/// </summary>
/// <remarks>
/// Runs in background jobs (nightly, manual, recalculation), never in a request: a month for the whole company
/// is tens of thousands of employee-days. It is internal to the server, so it takes internal employee IDs.
/// </remarks>
/// <param name="EmployeeIds">Internal IDs; null for every employee employed in the range.</param>
/// <param name="ProcessedBy">Stored as AttendanceDaily.ProcessedBy; null for <c>system</c>.</param>
/// <param name="RunId">Internal ID of the <see cref="ProcessingRun"/> to report progress to; null for nightly runs and recalculations.</param>
public sealed record ProcessAttendanceCommand(
    DateOnly FromDate,
    DateOnly ToDate,
    IReadOnlyList<long>? EmployeeIds = null,
    string? ProcessedBy = null,
    long? RunId = null)
    : ICommand<AttendanceProcessingSummary>
{
    public override string ToString() =>
        $"ProcessAttendanceCommand({FromDate:yyyy-MM-dd}..{ToDate:yyyy-MM-dd}, {(EmployeeIds is null ? "all" : EmployeeIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))} employees)";
}

/// <summary>What a processing run did.</summary>
/// <param name="EmployeeCount">Employees processed.</param>
/// <param name="DayCount">Employee-dates calculated.</param>
/// <param name="Created">New AttendanceDaily rows.</param>
/// <param name="Updated">Rows whose values changed, or removed rows restored.</param>
/// <param name="Unchanged">Rows already holding the calculated values, left untouched.</param>
/// <param name="Removed">Rows removed because the date is outside the employee's employment.</param>
/// <param name="Anomalies">Calculated days with an anomaly.</param>
/// <param name="Pending">Calculated days not closed yet.</param>
public sealed record AttendanceProcessingSummary(
    int EmployeeCount,
    int DayCount,
    int Created,
    int Updated,
    int Unchanged,
    int Removed,
    int Anomalies,
    int Pending)
{
    public static AttendanceProcessingSummary Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

    public AttendanceProcessingSummary Add(AttendanceProcessingSummary other) => new(
        EmployeeCount + other.EmployeeCount,
        DayCount + other.DayCount,
        Created + other.Created,
        Updated + other.Updated,
        Unchanged + other.Unchanged,
        Removed + other.Removed,
        Anomalies + other.Anomalies,
        Pending + other.Pending);

    public AttendanceProcessingCounts ToCounts() =>
        new(EmployeeCount, DayCount, Created, Updated, Unchanged, Removed, Anomalies, Pending);
}

internal sealed class ProcessAttendanceCommandValidator : AbstractValidator<ProcessAttendanceCommand>
{
    public ProcessAttendanceCommandValidator()
    {
        RuleFor(c => c.FromDate).MustBeScheduleDate();
        RuleFor(c => c.ToDate).MustBeScheduleDate().MustEndWithinRange(c => c.FromDate);
        RuleFor(c => c.ProcessedBy).MaximumLength(AttendanceDaily.ProcessedByMaxLength);
    }
}
