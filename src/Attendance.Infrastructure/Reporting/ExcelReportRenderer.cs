using System.Globalization;
using Attendance.Application.Reporting.Exports;
using Attendance.Domain.Common;
using Attendance.Domain.Reporting;
using ClosedXML.Excel;
using Microsoft.Extensions.Options;

namespace Attendance.Infrastructure.Reporting;

/// <summary>
/// Excel exports with ClosedXML (spec §2.3, FR-9.7): a company and report heading, a frozen header row (and the
/// employee columns of wide reports), set column widths, an autofilter, and real numbers with number formats, so
/// minutes add up as hours and dates sort as dates.
/// </summary>
internal sealed class ExcelReportRenderer(IOptions<ReportExportOptions> options) : IReportRenderer
{
    private const int HeaderRow = 3;

    public ReportFormat Format => ReportFormat.Excel;

    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public string Extension => ".xlsx";

    public byte[] Render(ReportDocument document)
    {
        using var workbook = new XLWorkbook();
        workbook.Properties.Title = document.Title;
        workbook.Properties.Company = options.Value.CompanyName;

        var sheet = workbook.Worksheets.Add(SheetName(document.Title));
        var lastColumn = document.Columns.Count;

        // Row 1: who and what; row 2: what it covers and when it was made.
        sheet.Cell(1, 1).Value = $"{options.Value.CompanyName} — {document.Title}";
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        sheet.Cell(2, 1).Value = string.Join("   ·   ", document.Criteria.Append($"Generated {Generated(document.GeneratedAtUtc)}"));
        sheet.Cell(2, 1).Style.Font.SetFontColor(XLColor.FromHtml("#4F6B72"));

        for (var c = 0; c < lastColumn; c++)
        {
            var column = document.Columns[c];
            var cell = sheet.Cell(HeaderRow, c + 1);
            cell.Value = column.Header;
            sheet.Column(c + 1).Width = column.Width;
            Align(cell.Style, column.Kind);
        }

        var header = sheet.Range(HeaderRow, 1, HeaderRow, lastColumn);
        header.Style.Font.SetBold()
            .Fill.SetBackgroundColor(XLColor.FromHtml("#E5ECEE"))
            .Alignment.SetWrapText()
            .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
            .Border.SetBottomBorder(XLBorderStyleValues.Thin);

        var row = HeaderRow + 1;
        foreach (var cells in document.Rows)
        {
            Write(sheet, row++, cells, document.Columns);
        }

        var lastDataRow = row - 1;
        if (document.Totals is { } totals)
        {
            Write(sheet, row, totals, document.Columns);
            sheet.Range(row, 1, row, lastColumn).Style.Font.SetBold()
                .Border.SetTopBorder(XLBorderStyleValues.Thin)
                .Fill.SetBackgroundColor(XLColor.FromHtml("#F6F9FA"));
            row++;
        }

        foreach (var line in document.Legend)
        {
            row++;
            sheet.Cell(row, 1).Value = line;
            sheet.Cell(row, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.FromHtml("#4F6B72"));
        }

        if (lastDataRow > HeaderRow)
        {
            sheet.Range(HeaderRow, 1, lastDataRow, lastColumn).SetAutoFilter();
        }

        sheet.SheetView.Freeze(HeaderRow, document.FrozenColumns);

        sheet.PageSetup.PageOrientation = document.Landscape ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
        sheet.PageSetup.FitToPages(1, 0);
        sheet.PageSetup.SetRowsToRepeatAtTop(HeaderRow, HeaderRow);
        sheet.PageSetup.Footer.Right.AddText(XLHFPredefinedText.PageNumber, XLHFOccurrence.AllPages);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void Write(IXLWorksheet sheet, int row, IReadOnlyList<object?> cells, IReadOnlyList<ReportColumn> columns)
    {
        for (var c = 0; c < columns.Count && c < cells.Count; c++)
        {
            var cell = sheet.Cell(row, c + 1);
            var kind = columns[c].Kind;
            Align(cell.Style, kind);

            switch (cells[c])
            {
                case null:
                    break;
                case string text:
                    cell.Value = text;
                    break;
                case int minutes when kind == ReportValueKind.Minutes:
                    // Excel time is a fraction of a day; [h]:mm keeps counting past 24 hours.
                    cell.Value = minutes / 1440d;
                    cell.Style.NumberFormat.Format = "[h]:mm";
                    break;
                case int number:
                    cell.Value = number;
                    cell.Style.NumberFormat.Format = "#,##0";
                    break;
                case decimal value when kind == ReportValueKind.Percent:
                    cell.Value = value;
                    cell.Style.NumberFormat.Format = "0.0%";
                    break;
                case decimal value when kind == ReportValueKind.Multiplier:
                    cell.Value = value;
                    cell.Style.NumberFormat.Format = "0.00\"×\"";
                    break;
                case decimal value:
                    cell.Value = value;
                    cell.Style.NumberFormat.Format = "#,##0.0#";
                    break;
                case DateOnly date:
                    cell.Value = date.ToDateTime(TimeOnly.MinValue);
                    cell.Style.NumberFormat.Format = "yyyy-mm-dd";
                    break;
                case DateTime time when kind == ReportValueKind.Time:
                    cell.Value = time;
                    cell.Style.NumberFormat.Format = "hh:mm";
                    break;
                case DateTime instant:
                    cell.Value = BusinessTime.ToLocal(instant);
                    cell.Style.NumberFormat.Format = "yyyy-mm-dd hh:mm";
                    break;
                default:
                    cell.Value = Convert.ToString(cells[c], CultureInfo.InvariantCulture);
                    break;
            }
        }
    }

    private static void Align(IXLStyle style, ReportValueKind kind) => style.Alignment.SetHorizontal(kind switch
    {
        ReportValueKind.Text => XLAlignmentHorizontalValues.Left,
        ReportValueKind.Code or ReportValueKind.Date or ReportValueKind.Time or ReportValueKind.Timestamp => XLAlignmentHorizontalValues.Center,
        _ => XLAlignmentHorizontalValues.Right,
    });

    private static string Generated(DateTime utc) =>
        BusinessTime.ToLocal(utc).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " (Asia/Dhaka)";

    /// <summary>Excel allows 31 characters and none of <c>[]:*?/\</c>.</summary>
    private static string SheetName(string title)
    {
        var name = new string([.. title.Where(ch => !"[]:*?/\\".Contains(ch))]);
        return name.Length <= 31 ? name : name[..31];
    }
}
