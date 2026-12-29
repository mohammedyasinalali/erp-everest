using System.Globalization;
using Everest.Api.Auth;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Programs;

public record ImportPreviewRow(int Row, string Action, string? University, string? Program, List<string> Changes, string? Error);

public record ImportPreview(
    List<ImportPreviewRow> Rows, int New, int Updated, int Unchanged, int Errors, List<string> NewUniversities);

public record ImportResult(int Created, int Updated, int Skipped);

/// <summary>Excel template and import for the fees catalog. Imports add and update; they never delete.</summary>
internal static class ImportEndpoints
{
    public const long MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxRows = 5000;

    public static RouteGroupBuilder MapProgramImportEndpoints(this RouteGroupBuilder programs)
    {
        var keep = Policies.For(Permissions.ManagePrograms);
        programs.MapGet("/template.xlsx", () => TypedResults.File(
                ProgramSheet.Template(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "everest-programs-template.xlsx"))
            .RequireAuthorization(keep);
        programs.MapPost("/import/preview", PreviewAsync).DisableAntiforgery().RequireAuthorization(keep);
        programs.MapPost("/import", ImportAsync).DisableAntiforgery().RequireAuthorization(keep);
        return programs;
    }

    private sealed record Plan(List<ImportPreviewRow> Rows, List<(ParsedRow Row, UniversityProgram? Existing)> Writes, List<string> NewUniversities);

    private static async Task<Results<Ok<ImportPreview>, ProblemHttpResult>> PreviewAsync(IFormFile? file, EverestDbContext db)
    {
        var (plan, problem) = await PlanAsync(file, db);
        if (problem is not null)
        {
            return problem;
        }

        var rows = plan!.Rows;
        return TypedResults.Ok(new ImportPreview(
            rows, rows.Count(r => r.Action == "new"), rows.Count(r => r.Action == "update"),
            rows.Count(r => r.Action == "unchanged"), rows.Count(r => r.Action == "error"), plan.NewUniversities));
    }

    private static async Task<Results<Ok<ImportResult>, ProblemHttpResult>> ImportAsync(IFormFile? file, EverestDbContext db)
    {
        var (plan, problem) = await PlanAsync(file, db);
        if (problem is not null)
        {
            return problem;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        // Names are unique only case-sensitively, so "Uni" and "UNI" can both exist: prefer an exact match.
        var all = await db.Universities.ToListAsync();
        var universities = all.GroupBy(u => u.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var created = 0;
        var updated = 0;
        foreach (var (row, existing) in plan!.Writes)
        {
            var key = row.University.ToLowerInvariant();
            var university = all.FirstOrDefault(u => u.Name == row.University) ?? universities.GetValueOrDefault(key);
            if (university is null)
            {
                university = new University(row.University, row.Country!, row.City);
                db.Universities.Add(university);
                universities[key] = university;
            }

            var input = row.Value! with { Notes = existing?.Notes };
            if (existing is null)
            {
                var program = new UniversityProgram(university, input.Name, input.Degree, input.Language, input.Fees);
                ProgramEndpoints.Apply(program, university, input);
                db.Programs.Add(program);
                created++;
            }
            else
            {
                ProgramEndpoints.Apply(existing, university, input);
                updated++;
            }
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Ok(new ImportResult(created, updated, plan.Rows.Count(r => r.Action == "error")));
    }

    /// <summary>Parses the file and decides, per row, what an import would do. Saves nothing.</summary>
    private static async Task<(Plan? Plan, ProblemHttpResult? Problem)> PlanAsync(IFormFile? file, EverestDbContext db)
    {
        if (file is null || file.Length == 0)
        {
            return (null, Problem("bad_file", "Choose the Excel file."));
        }

        if (file.Length > MaxFileBytes)
        {
            return (null, Problem("too_big", "The file must be 5 MB or smaller."));
        }

        List<ParsedRow> parsed;
        try
        {
            await using var stream = file.OpenReadStream();
            parsed = ProgramSheet.Parse(stream, MaxRows);
        }
        catch (ProgramSheet.SheetException ex)
        {
            return (null, Problem(ex.Code, ex.Message));
        }

        var names = parsed.Select(p => p.University.ToLower()).Distinct().ToList();
        var universities = await db.Universities.Where(u => names.Contains(u.Name.ToLower())).ToListAsync();
        var ids = universities.Select(u => u.Id).ToList();
        var programs = await db.Programs.Where(p => ids.Contains(p.UniversityId)).ToListAsync();

        var rows = new List<ImportPreviewRow>();
        var writes = new List<(ParsedRow, UniversityProgram?)>();
        var newUniversities = new List<string>();
        var seen = new Dictionary<string, int>();
        foreach (var row in parsed)
        {
            var label = row.Value is { } v ? $"{v.Degree} · {v.Name} · {v.Language}" : null;
            ImportPreviewRow Error(string message) => new(row.RowNumber, "error", row.University, label, [], message);

            if (row.Error is { } error)
            {
                rows.Add(Error(error));
                continue;
            }

            var input = row.Value!;
            var key = $"{row.University.ToLowerInvariant()}|{input.Name.Trim().ToLowerInvariant()}|{input.Degree}|{input.Language}|{input.Thesis}|{input.Distance}|{input.Evening}";
            if (seen.TryGetValue(key, out var first))
            {
                rows.Add(Error($"Same program as row {first}."));
                continue;
            }

            seen[key] = row.RowNumber;
            var university = universities.FirstOrDefault(u => u.Name == row.University)
                ?? universities.FirstOrDefault(u => string.Equals(u.Name, row.University, StringComparison.OrdinalIgnoreCase));
            if (university is null)
            {
                if (row.Country is null)
                {
                    rows.Add(Error("Country is required for a new university."));
                    continue;
                }

                if (!newUniversities.Contains(row.University, StringComparer.OrdinalIgnoreCase))
                {
                    newUniversities.Add(row.University);
                }
            }

            var existing = university is null ? null : programs.FirstOrDefault(p =>
                p.UniversityId == university.Id
                && string.Equals(p.Name, input.Name.Trim(), StringComparison.OrdinalIgnoreCase)
                && p.Degree == input.Degree && p.Language == input.Language && p.Thesis == input.Thesis
                && p.Distance == input.Distance && p.Evening == input.Evening);

            if (existing is null)
            {
                rows.Add(new(row.RowNumber, "new", row.University, label, [], null));
                writes.Add((row, null));
                continue;
            }

            var changes = Changes(existing, input);
            rows.Add(new(row.RowNumber, changes.Count == 0 ? "unchanged" : "update", row.University, label, changes, null));
            if (changes.Count > 0)
            {
                writes.Add((row, existing));
            }
        }

        return (new Plan(rows, writes, newUniversities), null);
    }

    private static List<string> Changes(UniversityProgram p, SaveProgramInput i)
    {
        var changes = new List<string>();
        void Compare(string column, object? before, object? after)
        {
            var a = Show(before);
            var b = Show(after);
            if (a != b)
            {
                changes.Add($"{column}: {a} → {b}");
            }
        }

        Compare("Faculty", p.Faculty, Trim(i.Faculty));
        Compare("Language note", p.LanguageNote, Trim(i.LanguageNote));
        Compare("Currency", p.Currency, i.Currency);
        Compare("Fees per year", p.AnnualFee, i.AnnualFee);
        Compare("Advance payment", p.AdvancePaymentFee, i.AdvancePayment);
        Compare("Prep school fees", p.PrepSchoolFee, i.PrepSchool);
        Compare("Deposit", p.Deposit, i.Deposit);
        Compare("Fees note", p.FeesNote, Trim(i.FeesNote));
        Compare("Status", p.Status, i.Status);
        Compare("Duration (years)", p.DurationYears, i.DurationYears);
        Compare("Academic year", p.AcademicYear, Trim(i.AcademicYear));
        return changes;
    }

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string Show(object? value) => value switch
    {
        null => "—",
        decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
        _ => value.ToString()!,
    };

    private static ProblemHttpResult Problem(string code, string title) =>
        TypedResults.Problem(title: title, statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
