using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Accounting.Wpf.Helpers;

namespace Accounting.Wpf.Services;

public sealed record ExportColumn<T>(
    string Header,
    Func<T, object?> ValueSelector,
    bool IsNumeric = false,
    bool IncludeInSum = false);

public sealed record ReportExportOptions(
    string ReportTitle,
    string ScopeLabel,
    IReadOnlyList<string> ActiveFilterSummaries);

public interface IReportExportService
{
    void ExportCsv<T>(
        string filePath,
        IReadOnlyList<T> rows,
        IReadOnlyList<ExportColumn<T>> columns,
        ReportExportOptions options);

    void ExportXlsx<T>(
        string filePath,
        IReadOnlyList<T> rows,
        IReadOnlyList<ExportColumn<T>> columns,
        ReportExportOptions options);

    void ShowPrintPreview<T>(
        IReadOnlyList<T> rows,
        IReadOnlyList<ExportColumn<T>> columns,
        ReportExportOptions options);
}

public sealed class ReportExportService : IReportExportService
{
    public void ExportCsv<T>(
        string filePath,
        IReadOnlyList<T> rows,
        IReadOnlyList<ExportColumn<T>> columns,
        ReportExportOptions options)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"\"گزارش: {EscapeCsv(options.ReportTitle)}\",\"محدوده: {EscapeCsv(options.ScopeLabel)}\",\"تاریخ تهیه: {PersianDateHelper.ToPersianDate(DateTime.Now, true)}\",\"تعداد رکورد: {rows.Count}\"");
        if (options.ActiveFilterSummaries.Count > 0)
            sb.AppendLine($"\"فیلترهای فعال: {EscapeCsv(string.Join(" | ", options.ActiveFilterSummaries))}\"");
        sb.AppendLine();

        sb.AppendLine(string.Join(",", columns.Select(c => $"\"{EscapeCsv(c.Header)}\"")));

        foreach (var row in rows)
        {
            var cells = columns.Select(c =>
            {
                var val = c.ValueSelector(row);
                var text = FormatValueForText(val);
                return $"\"{EscapeCsv(text)}\"";
            });
            sb.AppendLine(string.Join(",", cells));
        }

        if (columns.Any(c => c.IncludeInSum))
        {
            var summaryCells = columns.Select((c, idx) =>
            {
                if (idx == 0) return "\"جمع کل\"";
                if (!c.IncludeInSum) return "\"\"";
                var sum = rows.Sum(r => ToDecimal(c.ValueSelector(r)));
                return $"\"{sum.ToString("N0", CultureInfo.InvariantCulture)}\"";
            });
            sb.AppendLine(string.Join(",", summaryCells));
        }

        // UTF-8 with BOM so Microsoft Excel renders Persian text properly
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public void ExportXlsx<T>(
        string filePath,
        IReadOnlyList<T> rows,
        IReadOnlyList<ExportColumn<T>> columns,
        ReportExportOptions options)
    {
        if (File.Exists(filePath))
            File.Delete(filePath);

        using var archive = ZipFile.Open(filePath, ZipArchiveMode.Create);

        WriteZipEntry(archive, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
            </Types>
            """);

        WriteZipEntry(archive, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);

        WriteZipEntry(archive, "xl/_rels/workbook.xml.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
              <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            </Relationships>
            """);

        WriteZipEntry(archive, "xl/workbook.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets>
                <sheet name="گزارش" sheetId="1" r:id="rId1"/>
              </sheets>
            </workbook>
            """);

        WriteZipEntry(archive, "xl/styles.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <numFmts count="1">
                <numFmt numFmtId="164" formatCode="#,##0"/>
              </numFmts>
              <fonts count="3">
                <font><sz val="11"/><name val="Tahoma"/></font>
                <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Tahoma"/></font>
                <font><b/><sz val="11"/><color rgb="FF0F172A"/><name val="Tahoma"/></font>
              </fonts>
              <fills count="4">
                <fill><patternFill patternType="none"/></fill>
                <fill><patternFill patternType="gray125"/></fill>
                <fill><patternFill patternType="solid"><fgColor rgb="FF0F766E"/></patternFill></fill>
                <fill><patternFill patternType="solid"><fgColor rgb="FFF1F5F9"/></patternFill></fill>
              </fills>
              <borders count="2">
                <border><left/><right/><top/><bottom/><diagonal/></border>
                <border>
                  <left style="thin"><color rgb="FFCBD5E1"/></left>
                  <right style="thin"><color rgb="FFCBD5E1"/></right>
                  <top style="thin"><color rgb="FFCBD5E1"/></top>
                  <bottom style="thin"><color rgb="FFCBD5E1"/></bottom>
                </border>
              </borders>
              <cellStyleXfs count="1">
                <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>
              </cellStyleXfs>
              <cellXfs count="5">
                <xf numFmtId="0" fontId="0" fillId="0" borderId="1" applyBorder="1"/>
                <xf numFmtId="0" fontId="1" fillId="2" borderId="1" applyFont="1" applyFill="1" applyBorder="1"/>
                <xf numFmtId="164" fontId="0" fillId="0" borderId="1" applyNumberFormat="1" applyBorder="1"/>
                <xf numFmtId="0" fontId="2" fillId="3" borderId="1" applyFont="1" applyFill="1" applyBorder="1"/>
                <xf numFmtId="164" fontId="2" fillId="3" borderId="1" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"/>
              </cellXfs>
            </styleSheet>
            """);

        var sheetSb = new StringBuilder();
        sheetSb.AppendLine("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <sheetViews>
                <sheetView workbookViewId="0" rightToLeft="1"/>
              </sheetViews>
              <sheetData>
            """);

        int rowIdx = 1;
        AppendTextRow(sheetSb, rowIdx++, new[]
        {
            $"گزارش: {options.ReportTitle}",
            $"محدوده: {options.ScopeLabel}",
            $"تاریخ: {PersianDateHelper.ToPersianDate(DateTime.Now, true)}",
            $"تعداد رکورد: {rows.Count}"
        }, styleIndex: 3);

        if (options.ActiveFilterSummaries.Count > 0)
        {
            AppendTextRow(sheetSb, rowIdx++, new[]
            {
                $"فیلترهای فعال: {string.Join(" | ", options.ActiveFilterSummaries)}"
            }, styleIndex: 0);
        }

        rowIdx++; // blank separator
        AppendTextRow(sheetSb, rowIdx++, columns.Select(c => c.Header).ToArray(), styleIndex: 1);

        foreach (var item in rows)
        {
            sheetSb.Append($"<row r=\"{rowIdx}\">");
            for (int c = 0; c < columns.Count; c++)
            {
                var col = columns[c];
                var cellRef = $"{ColumnLetter(c)}{rowIdx}";
                var raw = col.ValueSelector(item);

                if (col.IsNumeric && TryGetNumericString(raw, out var numStr))
                {
                    sheetSb.Append($"<c r=\"{cellRef}\" s=\"2\"><v>{numStr}</v></c>");
                }
                else
                {
                    var text = SecurityElement.Escape(FormatValueForText(raw)) ?? string.Empty;
                    sheetSb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\" s=\"0\"><is><t>{text}</t></is></c>");
                }
            }
            sheetSb.AppendLine("</row>");
            rowIdx++;
        }

        if (columns.Any(c => c.IncludeInSum))
        {
            sheetSb.Append($"<row r=\"{rowIdx}\">");
            for (int c = 0; c < columns.Count; c++)
            {
                var col = columns[c];
                var cellRef = $"{ColumnLetter(c)}{rowIdx}";
                if (c == 0)
                {
                    sheetSb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\" s=\"3\"><is><t>جمع کل</t></is></c>");
                }
                else if (col.IncludeInSum)
                {
                    var sum = rows.Sum(r => ToDecimal(col.ValueSelector(r)));
                    sheetSb.Append($"<c r=\"{cellRef}\" s=\"4\"><v>{sum.ToString(CultureInfo.InvariantCulture)}</v></c>");
                }
                else
                {
                    sheetSb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\" s=\"3\"><is><t></t></is></c>");
                }
            }
            sheetSb.AppendLine("</row>");
        }

        sheetSb.AppendLine("</sheetData></worksheet>");
        WriteZipEntry(archive, "xl/worksheets/sheet1.xml", sheetSb.ToString());
    }

    public void ShowPrintPreview<T>(
        IReadOnlyList<T> rows,
        IReadOnlyList<ExportColumn<T>> columns,
        ReportExportOptions options)
    {
        var doc = new FlowDocument
        {
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = new FontFamily("Vazirmatn, IRANSansX, Segoe UI, Tahoma"),
            FontSize = 11,
            PagePadding = new Thickness(32),
            ColumnWidth = 99999
        };

        var header = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(15, 118, 110))
        };
        header.Inlines.Add(new Run(options.ReportTitle));
        doc.Blocks.Add(header);

        var meta = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 12),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105))
        };
        meta.Inlines.Add(new Run($"محدوده: {options.ScopeLabel}   |   تعداد رکورد: {rows.Count:N0}   |   تاریخ چاپ: {PersianDateHelper.ToPersianDate(DateTime.Now, true)}"));
        if (options.ActiveFilterSummaries.Count > 0)
        {
            meta.Inlines.Add(new LineBreak());
            meta.Inlines.Add(new Run($"فیلترهای فعال: {string.Join(" ، ", options.ActiveFilterSummaries)}"));
        }
        doc.Blocks.Add(meta);

        var table = new Table
        {
            CellSpacing = 0,
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            BorderThickness = new Thickness(0.75)
        };

        foreach (var _ in columns)
            table.Columns.Add(new TableColumn());

        var rowGroup = new TableRowGroup();
        var headerRow = new TableRow { Background = new SolidColorBrush(Color.FromRgb(15, 118, 110)) };
        foreach (var col in columns)
        {
            var cell = new TableCell(new Paragraph(new Run(col.Header))
            {
                Margin = new Thickness(6, 5, 6, 5),
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            })
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(0.5)
            };
            headerRow.Cells.Add(cell);
        }
        rowGroup.Rows.Add(headerRow);

        for (int i = 0; i < rows.Count; i++)
        {
            var item = rows[i];
            var tr = new TableRow
            {
                Background = i % 2 == 1
                    ? new SolidColorBrush(Color.FromRgb(248, 250, 252))
                    : Brushes.White
            };

            foreach (var col in columns)
            {
                var val = col.ValueSelector(item);
                var text = col.IsNumeric && val is decimal dec
                    ? CurrencyFormatHelper.FormatRial(dec)
                    : FormatValueForText(val);

                var p = new Paragraph(new Run(text))
                {
                    Margin = new Thickness(6, 4, 6, 4),
                    TextAlignment = col.IsNumeric ? TextAlignment.Left : TextAlignment.Right
                };
                tr.Cells.Add(new TableCell(p)
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    BorderThickness = new Thickness(0.5)
                });
            }

            rowGroup.Rows.Add(tr);
        }

        if (columns.Any(c => c.IncludeInSum))
        {
            var sumRow = new TableRow { Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)) };
            for (int c = 0; c < columns.Count; c++)
            {
                var col = columns[c];
                string text = c == 0
                    ? "جمع کل"
                    : col.IncludeInSum
                        ? CurrencyFormatHelper.FormatRial(rows.Sum(r => ToDecimal(col.ValueSelector(r))))
                        : string.Empty;

                sumRow.Cells.Add(new TableCell(new Paragraph(new Run(text))
                {
                    Margin = new Thickness(6, 5, 6, 5),
                    FontWeight = FontWeights.Bold
                })
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                    BorderThickness = new Thickness(0.5)
                });
            }
            rowGroup.Rows.Add(sumRow);
        }

        table.RowGroups.Add(rowGroup);
        doc.Blocks.Add(table);

        var viewer = new FlowDocumentScrollViewer
        {
            Document = doc,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var printButton = new Button
        {
            Content = "چاپ / خروجی پی‌دی‌اف",
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = Application.Current?.TryFindResource("PrimaryButtonStyle") as Style
        };
        printButton.Click += (_, _) =>
        {
            var dlg = new PrintDialog();
            if (dlg.ShowDialog() == true)
            {
                doc.PageHeight = dlg.PrintableAreaHeight;
                doc.PageWidth = dlg.PrintableAreaWidth;
                dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, options.ReportTitle);
            }
        };

        var root = new DockPanel { FlowDirection = FlowDirection.RightToLeft };
        DockPanel.SetDock(printButton, Dock.Top);
        root.Children.Add(printButton);
        root.Children.Add(viewer);

        var previewWindow = new Window
        {
            Title = $"پیش‌نمایش چاپ — {options.ReportTitle}",
            Width = 1040,
            Height = 720,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current?.MainWindow,
            Content = root
        };
        previewWindow.ShowDialog();
    }

    private static void WriteZipEntry(ZipArchive archive, string entryPath, string content)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static void AppendTextRow(StringBuilder sb, int rowIdx, IReadOnlyList<string> values, int styleIndex)
    {
        sb.Append($"<row r=\"{rowIdx}\">");
        for (int c = 0; c < values.Count; c++)
        {
            var cellRef = $"{ColumnLetter(c)}{rowIdx}";
            var text = SecurityElement.Escape(values[c]) ?? string.Empty;
            sb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\" s=\"{styleIndex}\"><is><t>{text}</t></is></c>");
        }
        sb.AppendLine("</row>");
    }

    private static string ColumnLetter(int zeroBasedIndex)
    {
        var dividend = zeroBasedIndex + 1;
        var columnName = string.Empty;
        while (dividend > 0)
        {
            int modulo = (dividend - 1) % 26;
            columnName = Convert.ToChar('A' + modulo) + columnName;
            dividend = (dividend - modulo) / 26;
        }
        return columnName;
    }

    private static string EscapeCsv(string value) => value.Replace("\"", "\"\"");

    private static string FormatValueForText(object? value) => value switch
    {
        null => string.Empty,
        DateTime dt => PersianDateHelper.ToPersianDate(dt, true),
        decimal dec => dec.ToString("N0", CultureInfo.InvariantCulture),
        bool b => b ? "بله" : "خیر",
        _ => value.ToString() ?? string.Empty
    };

    private static bool TryGetNumericString(object? value, out string formatted)
    {
        switch (value)
        {
            case decimal dec:
                formatted = dec.ToString(CultureInfo.InvariantCulture);
                return true;
            case int i:
                formatted = i.ToString(CultureInfo.InvariantCulture);
                return true;
            case long l:
                formatted = l.ToString(CultureInfo.InvariantCulture);
                return true;
            case double d:
                formatted = d.ToString(CultureInfo.InvariantCulture);
                return true;
            default:
                formatted = string.Empty;
                return false;
        }
    }

    private static decimal ToDecimal(object? value) => value switch
    {
        decimal d => d,
        int i => i,
        long l => l,
        double db => (decimal)db,
        _ => 0m
    };
}
