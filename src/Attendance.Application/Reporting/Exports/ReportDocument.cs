using Attendance.Domain.Reporting;

namespace Attendance.Application.Reporting.Exports;

/// <summary>
/// A report laid out as one table, ready for a renderer (FR-9.7). Each report is turned into this once, and the
/// Excel and PDF renderers draw any of them, so both formats always show the same columns and figures.
/// </summary>
/// <param name="Title">e.g. "Monthly Muster Roll".</param>
/// <param name="FileStem">The download's name without extension, e.g. <c>muster-roll-2026-11</c>.</param>
/// <param name="Criteria">What the report covers, one line each: "November 2026", "Department: Sewing".</param>
/// <param name="Landscape">For wide reports (the muster roll), in the PDF.</param>
/// <param name="FrozenColumns">Columns that stay in view while scrolling sideways (the employee).</param>
/// <param name="Totals">A last row of totals; null when the report has none.</param>
/// <param name="Legend">Notes below the table, e.g. the muster roll's letter codes.</param>
public sealed record ReportDocument(
    ReportKind Report,
    string Title,
    string FileStem,
    IReadOnlyList<string> Criteria,
    bool Landscape,
    int FrozenColumns,
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    IReadOnlyList<object?>? Totals,
    IReadOnlyList<string> Legend,
    DateTime GeneratedAtUtc);

/// <param name="Width">In Excel character widths; the PDF scales them to the page.</param>
public sealed record ReportColumn(string Header, ReportValueKind Kind, double Width);

/// <summary>How a cell's value is formatted. The value's CLR type follows the kind.</summary>
public enum ReportValueKind
{
    /// <summary>A string.</summary>
    Text,

    /// <summary>A short string centred in a narrow column, such as a status letter.</summary>
    Code,

    /// <summary>An int.</summary>
    Integer,

    /// <summary>A decimal shown with up to two places, e.g. leave days.</summary>
    Decimal,

    /// <summary>An int of minutes, shown as hours and minutes (Excel <c>[h]:mm</c>).</summary>
    Minutes,

    /// <summary>A DateOnly.</summary>
    Date,

    /// <summary>A DateTime (local wall-clock), shown as the time of day.</summary>
    Time,

    /// <summary>A DateTime in UTC, shown in Asia/Dhaka.</summary>
    Timestamp,

    /// <summary>A decimal from 0 to 1.</summary>
    Percent,

    /// <summary>A decimal such as 1.5, shown as 1.50×.</summary>
    Multiplier,
}

/// <summary>Draws a <see cref="ReportDocument"/> in one file format.</summary>
public interface IReportRenderer
{
    ReportFormat Format { get; }

    string ContentType { get; }

    /// <summary>Including the dot.</summary>
    string Extension { get; }

    byte[] Render(ReportDocument document);
}
