using System.Globalization;
using ClosedXML.Excel;

namespace Everest.Api.Imports;

/// <summary>The file isn't an Excel workbook we can read, or is larger than an import may be.</summary>
public sealed class XlsxException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>One sheet as text: row number (as Excel shows it) and the non-empty cells by column (1 = A).</summary>
public sealed record XlsxSheet(string Name, List<(int Row, Dictionary<int, string> Cells)> Rows);

/// <summary>
/// Reads an old Excel file's sheet as text, with ClosedXML (as the fees import does). Dates come back as
/// yyyy-MM-dd, numbers without separators, so a passport number stored as a number stays as typed.
/// </summary>
public static class XlsxReader
{
    public const long MaxFileBytes = 20 * 1024 * 1024;
    private const int MaxRows = 20_000;

    /// <summary>The names of the workbook's sheets, in order.</summary>
    public static List<string> SheetNames(Stream file)
    {
        using var book = Open(file);
        return book.Worksheets.Select(s => s.Name).ToList();
    }

    /// <summary>The sheet whose name matches <paramref name="name"/> (ignoring case and spaces), or null.</summary>
    public static XlsxSheet? ReadSheet(Stream file, string name)
    {
        using var book = Open(file);
        var sheet = book.Worksheets.FirstOrDefault(s => Same(s.Name, name));
        if (sheet is null)
        {
            return null;
        }

        var rows = new List<(int, Dictionary<int, string>)>();
        foreach (var row in sheet.RowsUsed())
        {
            if (rows.Count >= MaxRows)
            {
                throw new XlsxException("too_many_rows", $"A sheet can have at most {MaxRows} rows.");
            }

            var cells = new Dictionary<int, string>();
            foreach (var cell in row.CellsUsed())
            {
                if (Text(cell) is { Length: > 0 } text)
                {
                    cells[cell.Address.ColumnNumber] = text;
                }
            }

            if (cells.Count > 0)
            {
                rows.Add((row.RowNumber(), cells));
            }
        }

        return new XlsxSheet(sheet.Name, rows);
    }

    /// <summary>Titles and names compare without case or extra spaces: "Student  Name " is "STUDENT NAME".</summary>
    public static bool Same(string a, string b) => Normalize(a) == Normalize(b);

    public static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>
    /// A date from a cell: yyyy-MM-dd (what a date cell reads as), an Excel day number, or text in a common form
    /// (04/03/2001, 4.3.2001). Day-first, as in the company's files.
    /// </summary>
    public static DateOnly? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        text = text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
        {
            return serial is > 1 and < 2958466 ? DateOnly.FromDateTime(DateTime.FromOADate(serial)) : null;
        }

        string[] formats = ["yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "d.M.yyyy"];
        return DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    private static XLWorkbook Open(Stream file)
    {
        if (file.CanSeek && file.Length > MaxFileBytes)
        {
            throw new XlsxException("too_large", "The file must be 20 MB or smaller.");
        }

        file.Position = 0;
        try
        {
            return new XLWorkbook(file);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new XlsxException("bad_file", "The file isn't an Excel workbook (.xlsx).");
        }
    }

    private static string Text(IXLCell cell)
    {
        var value = cell.Value;
        return value.Type switch
        {
            XLDataType.DateTime => DateOnly.FromDateTime(value.GetDateTime()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            XLDataType.Number => value.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture),
            XLDataType.Boolean => value.GetBoolean() ? "TRUE" : "FALSE",
            XLDataType.Text => value.GetText().Trim(),
            _ => cell.GetFormattedString().Trim(),
        };
    }
}
