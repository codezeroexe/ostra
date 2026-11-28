using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Varavu.Core.Export;

/// <summary>Writes a <see cref="ReportDocument"/> to Excel or PDF (requirements §8.4).</summary>
public static class Exporters
{
    /// <summary>Indian digit grouping in Excel: 12,34,567.89.</summary>
    public const string IndianNumberFormat = "[>=10000000]##\\,##\\,##\\,##0.00;[>=100000]##\\,##\\,##0.00;##,##0.00";

    static Exporters()
    {
        // QuestPDF is free for individuals and small businesses under its Community licence.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static void ToExcel(ReportDocument doc, string path)
    {
        using var book = new XLWorkbook();
        string sheetName = new string(doc.Title.Where(c => !"[]:*?/\\".Contains(c)).Take(31).ToArray());
        IXLWorksheet ws = book.Worksheets.Add(sheetName.Length == 0 ? "Report" : sheetName);
        ws.Cell(1, 1).Value = doc.Title;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = doc.Period;
        ws.Cell(3, 1).Value = doc.GeneratedText;
        int row = 5;
        for (int c = 0; c < doc.Columns.Count; c++)
        {
            IXLCell cell = ws.Cell(row, c + 1);
            cell.Value = doc.Columns[c].Header;
            cell.Style.Font.Bold = true;
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            if (doc.Columns[c].IsNumber)
            {
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }
        }

        foreach (ReportRow r in doc.Rows)
        {
            row++;
            for (int c = 0; c < r.Cells.Count && c < doc.Columns.Count; c++)
            {
                ReportCell value = r.Cells[c];
                IXLCell cell = ws.Cell(row, c + 1);
                if (value.Number is decimal n && doc.Columns[c].IsNumber)
                {
                    cell.Value = n;
                    cell.Style.NumberFormat.Format = IndianNumberFormat;
                }
                else
                {
                    cell.Value = value.Text;
                }

                if (doc.Columns[c].IsNumber)
                {
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }

                if (r.Style != RowStyle.Normal)
                {
                    cell.Style.Font.Bold = true;
                }

                if (r.Style == RowStyle.Total)
                {
                    cell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                }
            }
        }

        if (doc.Note is not null)
        {
            ws.Cell(row + 2, 1).Value = doc.Note;
        }

        ws.Columns().AdjustToContents();
        book.SaveAs(path);
    }

    public static void ToPdf(ReportDocument doc, string path) => File.WriteAllBytes(path, ToPdfBytes(doc));

    public static byte[] ToPdfBytes(ReportDocument doc) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(doc.Columns.Count > 5 ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Header().Column(col =>
            {
                col.Item().Text(doc.Title).FontSize(15).SemiBold();
                col.Item().Text(doc.Period).FontSize(10);
                col.Item().PaddingBottom(8).Text(doc.GeneratedText).FontSize(8).FontColor(Colors.Grey.Darken1);
            });
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    foreach (ReportColumn c in doc.Columns)
                    {
                        cols.RelativeColumn(c.Width);
                    }
                });
                table.Header(h =>
                {
                    foreach (ReportColumn c in doc.Columns)
                    {
                        var cell = h.Cell().BorderBottom(1).PaddingVertical(4).PaddingHorizontal(3);
                        (c.IsNumber ? cell.AlignRight() : cell).Text(c.Header).SemiBold();
                    }
                });
                foreach (ReportRow r in doc.Rows)
                {
                    for (int c = 0; c < doc.Columns.Count; c++)
                    {
                        string text = c < r.Cells.Count ? r.Cells[c].Text : string.Empty;
                        var cell = table.Cell().PaddingVertical(3).PaddingHorizontal(3);
                        if (r.Style == RowStyle.Total)
                        {
                            cell = cell.BorderTop(0.6f);
                        }

                        if (doc.Columns[c].IsNumber)
                        {
                            cell = cell.AlignRight();
                        }

                        var span = cell.Text(text);
                        if (r.Style != RowStyle.Normal)
                        {
                            span.SemiBold();
                        }
                    }
                }
            });
            page.Footer().Row(row =>
            {
                row.RelativeItem().Text(doc.Note ?? string.Empty).FontSize(8);
                row.ConstantItem(90).AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8));
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
}
