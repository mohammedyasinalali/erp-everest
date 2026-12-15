using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Imports;

/// <summary>What happens to one row of the old file.</summary>
public enum ImportOutcome
{
    /// <summary>A student not on file yet: added, keeping their old ID.</summary>
    New,

    /// <summary>Already on file by passport, without an old ID: linked to it, filling only what's empty.</summary>
    Matched,

    /// <summary>Brought in by an earlier file with the same values: nothing to do.</summary>
    AlreadyImported,

    /// <summary>Something needs a person to look at it: set aside untouched, never guessed.</summary>
    Review,
}

/// <summary>
/// Imports the STUDENTS sheet of YEARLY_STUDENT_DATA (owner's column map: Passport Key, Student ID, Passport Number,
/// Student Name, Birth Date, Nationality). Matches by old ID, then passport, before adding anyone; a conflict is set
/// aside, and what's on file is never replaced. The preview and the import share this plan, so the import does
/// exactly what the preview showed.
/// </summary>
internal static class StudentImport
{
    public const string SheetName = "STUDENTS";

    public const string NameColumn = "Student Name";
    public const string IdColumn = "Student ID";
    public const string PassportColumn = "Passport Number";
    public const string BirthDateColumn = "Birth Date";
    public const string NationalityColumn = "Nationality";

    /// <summary>One row, read and decided.</summary>
    public sealed record PlannedRow(
        int Row,
        string? LegacyCode,
        string? Name,
        string? Passport,
        string? Country,
        string? Nationality,
        DateOnly? BirthDate,
        ImportOutcome Outcome,
        string? Reason,
        Student? Existing,
        Dictionary<string, string> Values);

    /// <summary>Reads the sheet and decides each row against what's on file.</summary>
    public static async Task<(string Sheet, List<PlannedRow> Rows)> PlanAsync(Stream file, EverestDbContext db)
    {
        var sheet = XlsxReader.ReadSheet(file, SheetName);
        if (sheet is null)
        {
            file.Position = 0;
            var names = XlsxReader.SheetNames(file);
            throw new XlsxException("sheet_missing", $"The file has no \"{SheetName}\" sheet (it has: {string.Join(", ", names)}).");
        }

        // The title row: the first one (of the top ten) with "Student Name".
        var header = sheet.Rows.Take(10).FirstOrDefault(r => r.Cells.Values.Any(v => XlsxReader.Same(v, NameColumn)));
        if (header.Cells is null)
        {
            throw new XlsxException("columns_missing", $"The \"{SheetName}\" sheet has no \"{NameColumn}\" column.");
        }

        var titles = header.Cells.ToDictionary(c => c.Key, c => c.Value);
        int? Find(string title) => titles.Where(t => XlsxReader.Same(t.Value, title)).Select(t => (int?)t.Key).FirstOrDefault();
        if (Find(IdColumn) is null)
        {
            throw new XlsxException("columns_missing", $"The \"{SheetName}\" sheet has no \"{IdColumn}\" column.");
        }

        var read = sheet.Rows
            .Where(r => r.Row > header.Row)
            .Select(r =>
            {
                string? Get(string title) => Find(title) is { } c && r.Cells.TryGetValue(c, out var v) ? v : null;
                var values = titles.Where(t => r.Cells.ContainsKey(t.Key)).ToDictionary(t => t.Value, t => r.Cells[t.Key]);
                return (r.Row, Id: Get(IdColumn), Name: Get(NameColumn), Passport: Get(PassportColumn),
                    Nationality: Get(NationalityColumn), Birth: Get(BirthDateColumn), Values: values);
            })
            .ToList();

        // What's on file for these old IDs and passports, in two queries.
        var ids = read.Select(r => r.Id).OfType<string>().Distinct().ToList();
        var byId = await db.Students.Where(s => s.LegacyCode != null && ids.Contains(s.LegacyCode))
            .ToDictionaryAsync(s => s.LegacyCode!);
        var keys = read.Select(r => r.Passport).OfType<string>().Select(Passports.Key).Distinct().ToList();
        var byPassport = await db.Students.Where(s => s.PassportKey != null && keys.Contains(s.PassportKey)).ToListAsync();

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPassports = new HashSet<(string, string)>();
        var plan = new List<PlannedRow>();
        foreach (var r in read)
        {
            var birth = XlsxReader.ParseDate(r.Birth);
            var country = Nationalities.CountryOf(r.Nationality);
            var key = r.Passport is { } p ? Passports.Key(p) : null;

            PlannedRow Decide(ImportOutcome outcome, string? reason = null, Student? existing = null) =>
                new(r.Row, r.Id, r.Name, r.Passport, country, r.Nationality, birth, outcome, reason, existing, r.Values);

            if (r.Name is null)
            {
                plan.Add(Decide(ImportOutcome.Review, "missing_name"));
                continue;
            }

            if (r.Id is null)
            {
                plan.Add(Decide(ImportOutcome.Review, "missing_id"));
                continue;
            }

            if (!seenIds.Add(r.Id))
            {
                plan.Add(Decide(ImportOutcome.Review, "duplicate_in_file"));
                continue;
            }

            if (r.Birth is not null && birth is null)
            {
                plan.Add(Decide(ImportOutcome.Review, "bad_date"));
                continue;
            }

            if (byId.TryGetValue(r.Id, out var imported))
            {
                var same = XlsxReader.Same(imported.FullName, r.Name) && (key is null || key == imported.PassportKey);
                plan.Add(same
                    ? Decide(ImportOutcome.AlreadyImported, existing: imported)
                    : Decide(ImportOutcome.Review, "differs_from_imported", imported));
                continue;
            }

            if (key is null)
            {
                plan.Add(Decide(ImportOutcome.New));
                continue;
            }

            if (country is null)
            {
                plan.Add(Decide(ImportOutcome.Review, "unknown_country"));
                continue;
            }

            if (key.Length < 5)
            {
                plan.Add(Decide(ImportOutcome.Review, "bad_passport"));
                continue;
            }

            if (!seenPassports.Add((country, key)))
            {
                plan.Add(Decide(ImportOutcome.Review, "duplicate_in_file"));
                continue;
            }

            var onFile = byPassport.FirstOrDefault(s => s.PassportKey == key && s.PassportCountry == country);
            if (onFile is null)
            {
                plan.Add(Decide(ImportOutcome.New));
            }
            else if (onFile.LegacyCode is not null)
            {
                plan.Add(Decide(ImportOutcome.Review, "passport_taken", onFile));
            }
            else if (!XlsxReader.Same(onFile.FullName, r.Name))
            {
                plan.Add(Decide(ImportOutcome.Review, "name_differs", onFile));
            }
            else
            {
                plan.Add(Decide(ImportOutcome.Matched, existing: onFile));
            }
        }

        return (sheet.Name, plan);
    }

    /// <summary>Adds the new students and links the matched ones. Returns how many of each.</summary>
    public static (int Created, int Matched) Apply(EverestDbContext db, IEnumerable<PlannedRow> plan)
    {
        int created = 0, matched = 0;
        foreach (var row in plan)
        {
            switch (row.Outcome)
            {
                case ImportOutcome.New:
                    var student = new Student(row.Name!);
                    student.UpdateDetails(row.Name!, row.Nationality, null, null, row.BirthDate);
                    if (row.Passport is not null)
                    {
                        student.SetPassport(row.Passport, row.Country);
                    }

                    student.SetLegacyCode(row.LegacyCode!);
                    db.Students.Add(student);
                    created++;
                    break;
                case ImportOutcome.Matched:
                    row.Existing!.SetLegacyCode(row.LegacyCode!);
                    row.Existing.FillBlanks(row.Nationality, row.BirthDate);
                    matched++;
                    break;
            }
        }

        return (created, matched);
    }
}
