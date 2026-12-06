using ClosedXML.Excel;
using PayrollManagementSystem.DTOs;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using System.Globalization;
using System.Text;
using QuestColors = QuestPDF.Helpers.Colors;
using QuestContainer = QuestPDF.Infrastructure.IContainer;
using QuestDocument = QuestPDF.Fluent.Document;
using QuestPageSizes = QuestPDF.Helpers.PageSizes;

namespace PayrollManagementSystem.Helpers;

// Turns a ReportResult into a file. The same object drives the screen, so
// exports always contain exactly the report that was generated.
public static class ReportExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static ReportExporter()
    {
        // QuestPDF Community license. Check that your organization qualifies.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
    }

    // ===== CSV =====

    public static byte[] ToCsv(ReportResult r)
    {
        var sb = new StringBuilder();

        sb.AppendLine(string.Join(",", r.Columns.Select(c => Escape(c.Header))));

        foreach (object?[] row in r.Rows)
            sb.AppendLine(CsvLine(r, row));

        if (r.Totals is not null)
            sb.AppendLine(CsvLine(r, r.Totals));

        // The byte-order mark makes Excel read the file as UTF-8.
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return utf8.GetPreamble().Concat(utf8.GetBytes(sb.ToString())).ToArray();
    }

    private static string CsvLine(ReportResult r, object?[] row) =>
        string.Join(",", row.Select((value, i) => Escape(ReportFormatter.ForCsv(value, r.Columns[i].Type))));

    private static string Escape(string text)
    {
        bool needsQuotes = text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r');
        return needsQuotes ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    // ===== Excel =====

    public static byte[] ToExcel(ReportResult r)
    {
        using var workbook = new XLWorkbook();
        IXLWorksheet sheet = workbook.Worksheets.Add("Report");

        int row = 1;

        if (!string.IsNullOrWhiteSpace(r.CompanyName))
        {
            sheet.Cell(row, 1).Value = r.CompanyName;
            sheet.Cell(row, 1).Style.Font.Bold = true;
            row++;
        }

        sheet.Cell(row, 1).Value = r.Title;
        sheet.Cell(row, 1).Style.Font.Bold = true;
        sheet.Cell(row, 1).Style.Font.FontSize = 14;
        row++;

        sheet.Cell(row, 1).Value = r.Subtitle;
        row++;

        sheet.Cell(row, 1).Value = "Generated " + r.GeneratedAt.ToString("MMM dd, yyyy h:mm tt", Inv);
        row += 2;

        int columnCount = r.Columns.Count;
        int headerRow = row;

        for (int c = 0; c < columnCount; c++)
        {
            IXLCell cell = sheet.Cell(headerRow, c + 1);
            cell.Value = r.Columns[c].Header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;

            if (ReportFormatter.IsNumeric(r.Columns[c].Type))
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }

        row++;

        foreach (object?[] values in r.Rows)
        {
            for (int c = 0; c < columnCount; c++)
                SetCell(sheet.Cell(row, c + 1), values[c], r.Columns[c].Type);

            row++;
        }

        if (r.Totals is not null)
        {
            for (int c = 0; c < columnCount; c++)
            {
                IXLCell cell = sheet.Cell(row, c + 1);
                SetCell(cell, r.Totals[c], r.Columns[c].Type);
                cell.Style.Font.Bold = true;
            }

            sheet.Range(row, 1, row, columnCount).Style.Border.TopBorder = XLBorderStyleValues.Thin;
            row++;
        }

        // Column widths from the longest text in each column (header, rows and totals).
        for (int c = 0; c < columnCount; c++)
        {
            int longest = r.Columns[c].Header.Length;

            foreach (object?[] values in r.Rows)
                longest = Math.Max(longest, ReportFormatter.Display(values[c], r.Columns[c].Type).Length);

            if (r.Totals is not null)
                longest = Math.Max(longest, ReportFormatter.Display(r.Totals[c], r.Columns[c].Type).Length);

            sheet.Column(c + 1).Width = Math.Min(Math.Max(longest + 3, 10), 45);
        }

        sheet.SheetView.FreezeRows(headerRow);

        row++;
        foreach (ReportKpi kpi in r.Kpis)
        {
            sheet.Cell(row, 1).Value = kpi.Label;
            sheet.Cell(row, 2).Value = kpi.Value;
            row++;
        }

        row++;
        foreach (string note in r.Notes)
        {
            sheet.Cell(row, 1).Value = "Note: " + note;
            row++;
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void SetCell(IXLCell cell, object? value, ReportColumnType type)
    {
        switch (value)
        {
            case null:
                break;
            case decimal d when type == ReportColumnType.Percent:
                cell.Value = (double)d;
                cell.Style.NumberFormat.Format = "0.0%";
                break;
            case decimal d when type == ReportColumnType.Money:
                cell.Value = (double)d;
                cell.Style.NumberFormat.Format = "\"₱\"#,##0.00;-\"₱\"#,##0.00";
                break;
            case decimal d:
                cell.Value = (double)d;
                cell.Style.NumberFormat.Format = "#,##0.00";
                break;
            case int i:
                cell.Value = i;
                cell.Style.NumberFormat.Format = "#,##0";
                break;
            case DateTime dt:
                cell.Value = dt;
                cell.Style.NumberFormat.Format = "mmm dd, yyyy";
                break;
            default:
                cell.Value = ReportFormatter.SafeText(value.ToString() ?? "");
                break;
        }
    }

    // ===== PDF =====

    public static byte[] ToPdf(ReportResult r)
    {
        bool landscape = r.Columns.Count > 7;
        float fontSize = r.Columns.Count > 14 ? 6.5f : r.Columns.Count > 10 ? 7.5f : 9f;

        var document = QuestDocument.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(landscape ? QuestPageSizes.A4.Landscape() : QuestPageSizes.A4);
                page.Margin(22);
                page.DefaultTextStyle(x => x.FontSize(fontSize));

                page.Header().Column(col =>
                {
                    if (!string.IsNullOrWhiteSpace(r.CompanyName))
                        col.Item().Text(r.CompanyName).FontSize(fontSize + 4).Bold();

                    col.Item().Text(r.Title).FontSize(fontSize + 3).Bold();
                    col.Item().Text(r.Subtitle).FontColor(QuestColors.Grey.Darken2);
                    col.Item().PaddingTop(2).PaddingBottom(6).LineHorizontal(0.75f);
                });

                page.Content().Column(col =>
                {
                    if (r.Kpis.Count > 0)
                    {
                        col.Item().PaddingBottom(6).Text(text =>
                        {
                            foreach (ReportKpi kpi in r.Kpis)
                            {
                                text.Span(kpi.Label + ": ").Bold();
                                text.Span(kpi.Value + "     ");
                            }
                        });
                    }

                    if (r.Rows.Count == 0)
                    {
                        col.Item().Text("No records match the selected filters.");
                    }
                    else
                    {
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                foreach (ReportColumn column in r.Columns)
                                    columns.RelativeColumn(Weight(column));
                            });

                            table.Header(header =>
                            {
                                foreach (ReportColumn column in r.Columns)
                                    WriteCell(header.Cell(), column.Header, column.Type, bold: true, shaded: true);
                            });

                            foreach (object?[] values in r.Rows)
                            {
                                for (int i = 0; i < r.Columns.Count; i++)
                                    WriteCell(table.Cell(), ReportFormatter.Display(values[i], r.Columns[i].Type), r.Columns[i].Type);
                            }

                            if (r.Totals is not null)
                            {
                                for (int i = 0; i < r.Columns.Count; i++)
                                    WriteCell(table.Cell(), ReportFormatter.Display(r.Totals[i], r.Columns[i].Type), r.Columns[i].Type, bold: true, shaded: true);
                            }
                        });
                    }

                    foreach (string note in r.Notes)
                        col.Item().PaddingTop(4).Text("Note: " + note).FontSize(fontSize - 1).FontColor(QuestColors.Grey.Darken2);
                });

                page.Footer().Row(footer =>
                {
                    footer.RelativeItem().Text("Generated " + r.GeneratedAt.ToString("MMM dd, yyyy h:mm tt", Inv)).FontSize(fontSize - 1);

                    footer.RelativeItem().AlignRight().Text(text =>
                    {
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" of ");
                        text.TotalPages();
                    });
                });
            });
        });

        return document.GeneratePdf();
    }

    private static float Weight(ReportColumn column)
    {
        if (column.Header == "Employee ID")
            return 1.1f;

        return column.Type switch
        {
            ReportColumnType.Text => 1.9f,
            ReportColumnType.Money => 1.4f,
            ReportColumnType.Date => 1.3f,
            _ => 1f
        };
    }

    private static void WriteCell(QuestContainer container, string text, ReportColumnType type, bool bold = false, bool shaded = false)
    {
        QuestContainer cell = container
            .BorderBottom(0.5f)
            .BorderColor(QuestColors.Grey.Lighten1);

        if (shaded)
            cell = cell.Background(QuestColors.Grey.Lighten3);

        cell = cell.PaddingVertical(2).PaddingHorizontal(3);

        if (ReportFormatter.IsNumeric(type))
            cell = cell.AlignRight();

        if (bold)
            cell.Text(text).Bold();
        else
            cell.Text(text);
    }
}