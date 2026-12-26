using System.Globalization;
using ClosedXML.Excel;
using static Everest.Api.Exports.ExportText;

namespace Everest.Api.Exports;

/// <summary>A column: its title's key in <see cref="ExportText"/> and what it shows of a row (text, a number or a date).</summary>
internal sealed record ExportColumn<T>(string Title, Func<T, object?> Value);

/// <summary>A table as an Excel file, with where it came from above it (R11-04).</summary>
internal static class ExportSheet
{
    public static byte[] Write<T>(
        string table, string filter, bool searched, string by, DateTime at, string lang, IReadOnlyList<T> rows, IReadOnlyList<ExportColumn<T>> columns)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet(Word(table, lang));
        sheet.RightToLeft = lang == "ar";

        sheet.Cell(1, 1).SetValue($"Everest ERP · {Word(table, lang)}").Style.Font.SetBold().Font.SetFontSize(14);
        sheet.Cell(2, 1).SetValue($"{Word("by", lang)}: {by}");
        sheet.Cell(3, 1).SetValue($"{Word("at", lang)}: {at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} ({Word("istanbul", lang)})");
        sheet.Cell(4, 1).SetValue(
            $"{Word("filter", lang)}: {Word(filter, lang)}{(searched ? $" + {Word("search", lang)}" : "")} · {Word("rows", lang)}: {rows.Count}");

        const int header = 6;
        for (var c = 0; c < columns.Count; c++)
        {
            sheet.Cell(header, c + 1).SetValue(Word(columns[c].Title, lang));
            for (var r = 0; r < rows.Count; r++)
            {
                var cell = sheet.Cell(header + 1 + r, c + 1);
                // Set as values, so a name that starts with "=" stays text and never runs as a formula.
                switch (columns[c].Value(rows[r]))
                {
                    case int number:
                        cell.SetValue(number);
                        break;
                    case DateOnly date:
                        cell.SetValue(date.ToDateTime(TimeOnly.MinValue)).Style.DateFormat.SetFormat("yyyy-mm-dd");
                        break;
                    case string text:
                        cell.SetValue(text);
                        break;
                }
            }

            sheet.Column(c + 1).Width = 20;
        }

        sheet.Range(header, 1, header, columns.Count).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#e8edf5"));
        sheet.SheetView.FreezeRows(header);
        using var file = new MemoryStream();
        book.SaveAs(file);
        return file.ToArray();
    }
}
