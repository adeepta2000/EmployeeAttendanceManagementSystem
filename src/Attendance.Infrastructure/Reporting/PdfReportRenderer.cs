using System.Globalization;
using Attendance.Application.Reporting.Exports;
using Attendance.Domain.Common;
using Attendance.Domain.Reporting;
using Microsoft.Extensions.Options;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Attendance.Infrastructure.Reporting;

/// <summary>
/// PDF exports with QuestPDF (spec §2.3, FR-9.7): the company and report heading on every page, the table header
/// repeated on every page, "Page n of m" in the footer, and A4 landscape for wide reports such as the muster roll.
/// </summary>
internal sealed class PdfReportRenderer(IOptions<ReportExportOptions> options) : IReportRenderer
{
    private const string Ink = "#0B2A30";
    private const string Muted = "#4F6B72";
    private const string Rule = "#D5E0E3";
    private const string HeaderFill = "#E5ECEE";
    private const string TotalsFill = "#F6F9FA";

    static PdfReportRenderer()
    {
        // QuestPDF's Community licence; see Directory.Packages.props.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public ReportFormat Format => ReportFormat.Pdf;

    public string ContentType => "application/pdf";

    public string Extension => ".pdf";

    public byte[] Render(ReportDocument document)
    {
        // The muster roll has 40-odd columns: a smaller type keeps a month on the page width.
        var fontSize = document.Columns.Count > 20 ? 6f : 7.5f;
        var company = options.Value.CompanyName;

        return Document.Create(container => container.Page(page =>
        {
            page.Size(document.Landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(text => text.FontSize(fontSize).FontColor(Ink));

            page.Header().PaddingBottom(8).Column(header =>
            {
                header.Item().Text(company).FontSize(13).Bold();
                header.Item().Text(document.Title).FontSize(11).SemiBold();
                header.Item().Text(string.Join("   ·   ", document.Criteria)).FontSize(8).FontColor(Muted);
                header.Item().PaddingTop(4).LineHorizontal(0.75f).LineColor(Rule);
            });

            page.Content().Column(content =>
            {
                content.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        foreach (var column in document.Columns)
                        {
                            columns.RelativeColumn((float)column.Width);
                        }
                    });

                    table.Header(header =>
                    {
                        foreach (var column in document.Columns)
                        {
                            Align(header.Cell().Background(HeaderFill).BorderBottom(0.75f).BorderColor(Muted).PaddingVertical(3).PaddingHorizontal(2), column.Kind)
                                .Text(column.Header).Bold();
                        }
                    });

                    foreach (var row in document.Rows)
                    {
                        AddRow(table, row, document.Columns, bold: false);
                    }

                    if (document.Totals is { } totals)
                    {
                        AddRow(table, totals, document.Columns, bold: true);
                    }
                });

                if (document.Rows.Count == 0)
                {
                    content.Item().PaddingTop(12).Text("Nothing matches these filters.").FontColor(Muted);
                }

                foreach (var line in document.Legend)
                {
                    content.Item().PaddingTop(4).Text(line).FontSize(7).Italic().FontColor(Muted);
                }
            });

            page.Footer().Row(footer =>
            {
                footer.RelativeItem().Text($"Generated {Generated(document.GeneratedAtUtc)}").FontSize(7).FontColor(Muted);
                footer.RelativeItem().AlignRight().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(7).FontColor(Muted));
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static void AddRow(TableDescriptor table, IReadOnlyList<object?> cells, IReadOnlyList<ReportColumn> columns, bool bold)
    {
        for (var c = 0; c < columns.Count; c++)
        {
            var cell = table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(2).PaddingHorizontal(2);
            if (bold)
            {
                cell = cell.Background(TotalsFill);
            }

            var text = Align(cell, columns[c].Kind).Text(FormatValue(c < cells.Count ? cells[c] : null, columns[c].Kind));
            if (bold)
            {
                text.Bold();
            }
        }
    }

    private static IContainer Align(IContainer cell, ReportValueKind kind) => kind switch
    {
        ReportValueKind.Text => cell.AlignLeft(),
        ReportValueKind.Code or ReportValueKind.Date or ReportValueKind.Time or ReportValueKind.Timestamp => cell.AlignCenter(),
        _ => cell.AlignRight(),
    };

    /// <summary>The cell as text, formatted like the Excel export's number formats.</summary>
    internal static string FormatValue(object? value, ReportValueKind kind) => value switch
    {
        null => string.Empty,
        string text => text,
        int minutes when kind == ReportValueKind.Minutes =>
            string.Create(CultureInfo.InvariantCulture, $"{(minutes < 0 ? "-" : "")}{Math.Abs(minutes) / 60}:{Math.Abs(minutes) % 60:D2}"),
        int number => number.ToString("#,##0", CultureInfo.InvariantCulture),
        decimal rate when kind == ReportValueKind.Percent => rate.ToString("0.0%", CultureInfo.InvariantCulture),
        decimal factor when kind == ReportValueKind.Multiplier => factor.ToString("0.00", CultureInfo.InvariantCulture) + "×",
        decimal number => number.ToString("#,##0.0#", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime time when kind == ReportValueKind.Time => time.ToString("HH:mm", CultureInfo.InvariantCulture),
        DateTime instant => BusinessTime.ToLocal(instant).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static string Generated(DateTime utc) =>
        BusinessTime.ToLocal(utc).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " (Asia/Dhaka)";
}
