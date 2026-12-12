using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Api.Programs;

/// <summary>One data row of an import file, parsed. <see cref="Error"/> is set when the row can't be used.</summary>
public record ParsedRow(
    int RowNumber,
    string University,
    string? Country,
    string? City,
    SaveProgramInput? Value,
    string? Error);

/// <summary>The company's Excel template for the fees catalog: writing it, and reading files filled in from it.</summary>
public static partial class ProgramSheet
{
    public const string SheetName = "Programs";

    public static readonly string[] Columns =
    [
        "University", "Country", "City", "Faculty", "Major", "Degree", "Language", "Language note", "Currency",
        "Fees per year", "Advance payment", "Prep school fees", "Deposit", "Fees note", "Thesis", "Distance",
        "Evening", "Status", "Duration (years)", "Academic year",
    ];

    // Words accepted in the three app languages (compared trimmed, case-insensitive).
    private static readonly Dictionary<string, Degree> Degrees = Words<Degree>(
        (Degree.Associate, ["Associate", "Önlisans", "On lisans", "دبلوم"]),
        (Degree.Bachelor, ["Bachelor", "Lisans", "بكالوريوس"]),
        (Degree.Master, ["Master", "Yüksek Lisans", "ماجستير"]),
        (Degree.PhD, ["PhD", "Doktora", "دكتوراه"]));

    private static readonly Dictionary<string, StudyLanguage> Languages = Words<StudyLanguage>(
        (StudyLanguage.English, ["English", "İngilizce", "Ingilizce", "إنكليزي", "انكليزي", "إنجليزي", "انجليزي"]),
        (StudyLanguage.Turkish, ["Turkish", "Türkçe", "Turkce", "تركي"]),
        (StudyLanguage.Arabic, ["Arabic", "Arapça", "عربي"]),
        (StudyLanguage.German, ["German", "Almanca", "ألماني", "الماني"]),
        (StudyLanguage.French, ["French", "Fransızca", "فرنسي"]),
        (StudyLanguage.Russian, ["Russian", "Rusça", "روسي"]),
        (StudyLanguage.TurkishEnglish, ["Mixed", "TR-EN", "TurkishEnglish", "Karma", "مختلط"]));

    private static readonly Dictionary<string, bool> YesNo = Words<bool>(
        (true, ["Yes", "Evet", "نعم", "Y", "1", "True"]),
        (false, ["No", "Hayır", "Hayir", "لا", "N", "0", "False"]));

    private static readonly Dictionary<string, ProgramStatus> Statuses = Words<ProgramStatus>(
        (ProgramStatus.Available, ["Available", "Open", "Açık", "Acik", "متاح"]),
        (ProgramStatus.QuotaFull, ["Quota full", "QuotaFull", "Full", "Kontenjan dolu", "Dolu", "المقاعد ممتلئة", "ممتلئ"]));

    private static Dictionary<string, T> Words<T>(params (T Value, string[] Words)[] groups) =>
        groups.SelectMany(g => g.Words.Select(w => (w, g.Value)))
            .ToDictionary(x => x.w, x => x.Value, StringComparer.OrdinalIgnoreCase);

    public static byte[] Template()
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet(SheetName);
        for (var c = 0; c < Columns.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = Columns[c];
        }

        object?[] example =
        [
            "Istanbul Aydın University", "Turkey", "Istanbul", "Engineering", "Computer Engineering", "Bachelor", "English", null,
            "USD", 6500, 5850, 6500, 3250, null, null, "No", "No", "Available", 4, "2026-2027",
        ];
        for (var c = 0; c < example.Length; c++)
        {
            sheet.Cell(2, c + 1).Value = example[c] switch
            {
                null => Blank.Value,
                int n => n,
                var v => v.ToString(),
            };
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents();

        var allowed = book.AddWorksheet("Allowed values");
        string[][] lists =
        [
            ["Degree", .. Enum.GetNames<Degree>()],
            ["Language", .. Enum.GetNames<StudyLanguage>().Select(n => n == nameof(StudyLanguage.TurkishEnglish) ? "Mixed" : n)],
            ["Currency", .. Enum.GetNames<Currency>()],
            ["Thesis / Distance / Evening", "Yes", "No", "(Thesis: Master only; leave empty otherwise)"],
            ["Status", "Available", "Quota full"],
            ["Fees", "Numbers like 6500 or 6,500; empty or N/A when unknown"],
        ];
        for (var c = 0; c < lists.Length; c++)
        {
            for (var r = 0; r < lists[c].Length; r++)
            {
                allowed.Cell(r + 1, c + 1).Value = lists[c][r];
            }
        }

        allowed.Row(1).Style.Font.Bold = true;
        allowed.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Thrown when the file isn't a usable workbook (with an API problem code).</summary>
    public sealed class SheetException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }

    /// <summary>
    /// Reads the data rows. Blank rows are skipped; universities are returned by name for the
    /// caller to resolve. Doesn't check against the database or for duplicates.
    /// </summary>
    public static List<ParsedRow> Parse(Stream file, int maxRows)
    {
        XLWorkbook book;
        try
        {
            book = new XLWorkbook(file);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new SheetException("bad_file", "The file isn't an Excel workbook (.xlsx).");
        }

        using (book)
        {
            var sheet = book.TryGetWorksheet(SheetName, out var named) ? named : book.Worksheets.First();
            var header = sheet.Row(1);
            var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var cell in header.CellsUsed())
            {
                index.TryAdd(cell.GetString().Trim(), cell.Address.ColumnNumber);
            }

            var missing = Columns.Where(c => !index.ContainsKey(c)).ToList();
            if (missing.Count > 0)
            {
                throw new SheetException("bad_file", $"Missing columns: {string.Join(", ", missing)}. Use the template.");
            }

            var rows = new List<ParsedRow>();
            var last = sheet.LastRowUsed()?.RowNumber() ?? 1;
            for (var r = 2; r <= last; r++)
            {
                var row = sheet.Row(r);
                if (Columns.All(c => row.Cell(index[c]).IsEmpty()))
                {
                    continue;
                }

                if (rows.Count == maxRows)
                {
                    throw new SheetException("too_many_rows", $"At most {maxRows} rows per file.");
                }

                rows.Add(ParseRow(r, c => row.Cell(index[c])));
            }

            return rows;
        }
    }

    private static ParsedRow ParseRow(int number, Func<string, IXLCell> cell)
    {
        string? Text(string column) => cell(column).GetFormattedString().Trim() is { Length: > 0 } s ? s : null;
        var university = Text("University") ?? "";
        var country = Text("Country");
        var city = Text("City");
        ParsedRow Fail(string error) => new(number, university, country, city, null, error);

        if (university.Length == 0)
        {
            return Fail("University is required.");
        }

        if (Text("Major") is not { } major)
        {
            return Fail("Major is required.");
        }

        if (!TryWord(Text("Degree"), Degrees, "Degree", out var degree, out var error)
            || !TryWord(Text("Language"), Languages, "Language", out var language, out error)
            || !TryWord(Text("Currency"), Enum.GetNames<Currency>().ToDictionary(n => n, Enum.Parse<Currency>, StringComparer.OrdinalIgnoreCase), "Currency", out var currency, out error)
            || !TryWord(Text("Distance") ?? "No", YesNo, "Distance", out var distance, out error)
            || !TryWord(Text("Evening") ?? "No", YesNo, "Evening", out var evening, out error)
            || !TryWord(Text("Status") ?? "Available", Statuses, "Status", out var status, out error))
        {
            return Fail(error!);
        }

        bool? thesis = null;
        if (Text("Thesis") is { } thesisText)
        {
            if (!TryWord(thesisText, YesNo, "Thesis", out var t, out error))
            {
                return Fail(error!);
            }

            thesis = t;
        }

        decimal? annual = null, advance = null, prep = null, deposit = null, duration = null;
        foreach (var (column, set) in new (string, Action<decimal?>)[]
                 {
                     ("Fees per year", v => annual = v), ("Advance payment", v => advance = v),
                     ("Prep school fees", v => prep = v), ("Deposit", v => deposit = v),
                     ("Duration (years)", v => duration = v),
                 })
        {
            if (!TryNumber(cell(column), out var value))
            {
                return Fail($"{column}: \"{Text(column)}\" isn't a number.");
            }

            set(value);
        }

        if (annual is null)
        {
            return Fail("Fees per year is required.");
        }

        var input = new SaveProgramInput(
            Guid.Empty, major, Text("Faculty"), degree, language, Text("Language note"), currency, annual.Value,
            advance, prep, deposit, Text("Fees note"), thesis, distance, evening, status, duration, Text("Academic year"), null);

        // The same rules as the staff form, so a row that previews fine also saves.
        try
        {
            var probe = new University(university, country ?? "-");
            new UniversityProgram(probe, major, degree, language, input.Fees);
            ProgramEndpoints.Apply(new UniversityProgram(probe, major, degree, language, input.Fees), probe, input);
        }
        catch (DomainException ex)
        {
            return Fail(ex.Message);
        }

        if (TooLong(university, country, city, input) is { } tooLong)
        {
            return Fail(tooLong);
        }

        return new ParsedRow(number, university, country, city, input, null);
    }

    /// <summary>The column sizes in the database, so a row that previews fine never fails the whole import.</summary>
    private static string? TooLong(string university, string? country, string? city, SaveProgramInput i) =>
        university.Length > 200 ? "University is at most 200 characters."
        : country?.Length > 100 ? "Country is at most 100 characters."
        : city?.Length > 100 ? "City is at most 100 characters."
        : i.Name.Length > 200 ? "Major is at most 200 characters."
        : i.Faculty?.Length > 200 ? "Faculty is at most 200 characters."
        : i.LanguageNote?.Length > 40 ? "Language note is at most 40 characters."
        : i.AcademicYear?.Length > 20 ? "Academic year is at most 20 characters."
        : i.FeesNote?.Length > 300 ? "Fees note is at most 300 characters."
        : i.Notes?.Length > 2000 ? "Notes are at most 2000 characters."
        : null;

    private static bool TryWord<T>(string? text, Dictionary<string, T> words, string column, out T value, out string? error)
    {
        if (text is not null && words.TryGetValue(text.Trim(), out value!))
        {
            error = null;
            return true;
        }

        value = default!;
        error = text is null
            ? $"{column} is required."
            : $"{column}: \"{text}\" isn't one of the allowed values (see the \"Allowed values\" sheet).";
        return false;
    }

    /// <summary>Numbers as Excel stores them, or typed as text: "6,500", "$5850", "6500.00"; empty, "-" and "N/A" mean none.</summary>
    private static bool TryNumber(IXLCell cell, out decimal? value)
    {
        value = null;
        if (cell.IsEmpty())
        {
            return true;
        }

        if (cell.Value.IsNumber)
        {
            value = Math.Round((decimal)cell.Value.GetNumber(), 2);
            return true;
        }

        var text = cell.GetFormattedString().Trim();
        if (text.Length == 0 || text is "-" or "—" || text.Equals("N/A", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text.StartsWith('-'))
        {
            return false;
        }

        text = NotNumber().Replace(text, "");
        if (text.Contains(',') && text.Contains('.'))
        {
            text = text.Replace(",", "");
        }
        else if (Thousands().IsMatch(text))
        {
            text = text.Replace(",", "");
        }
        else
        {
            text = text.Replace(',', '.');
        }

        if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"[^\d.,]")]
    private static partial Regex NotNumber();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+$")]
    private static partial Regex Thousands();
}
