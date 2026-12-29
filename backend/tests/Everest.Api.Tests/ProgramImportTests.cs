using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Everest.Api.Programs;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class ProgramImportTests(ApiFactory factory)
{
    private static readonly string[] Header =
    [
        "University", "Country", "City", "Faculty", "Major", "Degree", "Language", "Language note", "Currency",
        "Fees per year", "Advance payment", "Prep school fees", "Deposit", "Fees note", "Thesis", "Distance",
        "Evening", "Status", "Duration (years)", "Academic year",
    ];

    /// <summary>A workbook in the template's layout; each row is the 20 cells in <see cref="Header"/> order.</summary>
    private static MultipartFormDataContent Workbook(params object?[][] rows)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Programs");
        for (var c = 0; c < Header.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = Header[c];
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 2, c + 1).Value = rows[r][c] switch
                {
                    null => Blank.Value,
                    decimal d => d,
                    int i => i,
                    var v => v.ToString(),
                };
            }
        }

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return File(stream.ToArray());
    }

    private static MultipartFormDataContent File(byte[] bytes, string contentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", string name = "programs.xlsx")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", name } };
    }

    private static object?[] Row(string university, string major = "Computer Engineering", object? fee = null,
        string degree = "Bachelor", string language = "English", string? thesis = null, string distance = "No",
        string evening = "No", string status = "Available", object? advance = null, string currency = "USD") =>
        [university, "Turkey", "Istanbul", "Engineering", major, degree, language, null, currency, fee ?? 6500m, advance, null, null, null,
            thesis, distance, evening, status, 4m, "2026-2027"];

    private static async Task<ImportPreview> PreviewAsync(HttpClient staff, MultipartFormDataContent file)
    {
        var response = await staff.PostAsync("/api/programs/import/preview", file);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ImportPreview>(ProgramsTests.Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static string NewName() => $"Import U {Guid.NewGuid():N}";

    [Fact]
    public async Task Template_has_the_columns_in_order()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var response = await staff.GetAsync("/api/programs/template.xlsx");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var book = new XLWorkbook(await response.Content.ReadAsStreamAsync());
        var sheet = book.Worksheet("Programs");
        Assert.Equal(Header, Enumerable.Range(1, Header.Length).Select(c => sheet.Cell(1, c).GetString()));
        Assert.False(sheet.Cell(2, 1).IsEmpty());
        Assert.True(book.TryGetWorksheet("Allowed values", out _));
    }

    [Fact]
    public async Task Preview_marks_new_update_unchanged_and_errors()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var universityId = await ProgramsTests.UniversityAsync(staff);
        using var u = JsonDocument.Parse(await staff.GetStringAsync("/api/universities"));
        var name = u.RootElement.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == universityId).GetProperty("name").GetString()!;
        await ProgramsTests.CreateAsync(staff, ProgramsTests.Body(universityId, durationYears: 4));
        await ProgramsTests.CreateAsync(staff, ProgramsTests.Body(universityId, name: "Law", durationYears: 4));

        var preview = await PreviewAsync(staff, Workbook(
            Row(name),                                // unchanged
            Row(name, major: "Law", fee: 7000m),      // update
            Row(name, major: "Nursing"),              // new
            Row(name, major: "Medicine", degree: "Doctorate")));  // error

        Assert.Equal(["unchanged", "update", "new", "error"], preview.Rows.Select(r => r.Action));
        Assert.Contains(preview.Rows[1].Changes, c => c.Contains("6500") && c.Contains("7000"));
        Assert.Equal(5, preview.Rows[3].Row);
        Assert.Contains("Degree", preview.Rows[3].Error);
        Assert.Equal((1, 1, 1, 1), (preview.New, preview.Updated, preview.Unchanged, preview.Errors));
        Assert.Empty(preview.NewUniversities);

        // Nothing was saved.
        using var list = JsonDocument.Parse(await staff.GetStringAsync($"/api/programs?university={universityId}"));
        Assert.Equal(2, list.RootElement.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Preview_accepts_text_numbers_localized_words_and_blank_rows()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var name = NewName();
        var preview = await PreviewAsync(staff, Workbook(
            Row(name, fee: "6,500", advance: "$5850", language: "إنكليزي", degree: "بكالوريوس", evening: "نعم"),
            [null, null, null],
            Row(name, major: "Law", fee: "N/A"),
            Row(name, major: "Dentistry", degree: "Yüksek Lisans", language: "Türkçe", thesis: "Evet", distance: "Hayır", status: "Kontenjan dolu")));

        Assert.Equal(["new", "error", "new"], preview.Rows.Select(r => r.Action));
        Assert.Equal(4, preview.Rows[1].Row);
        Assert.Contains("Fees per year", preview.Rows[1].Error);
        Assert.Equal([name], preview.NewUniversities);
    }

    [Fact]
    public async Task Duplicate_rows_in_one_file_are_reported()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var name = NewName();
        var preview = await PreviewAsync(staff, Workbook(Row(name), Row(name, major: "computer engineering ")));

        Assert.Equal("error", preview.Rows[1].Action);
        Assert.Equal("Same program as row 2.", preview.Rows[1].Error);
    }

    [Fact]
    public async Task Import_creates_universities_and_programs_and_never_deletes()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var universityId = await ProgramsTests.UniversityAsync(staff);
        using var u = JsonDocument.Parse(await staff.GetStringAsync("/api/universities"));
        var existing = u.RootElement.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == universityId).GetProperty("name").GetString()!;
        var kept = await ProgramsTests.CreateAsync(staff, ProgramsTests.Body(universityId, name: "Architecture"));
        var created = NewName();

        var response = await staff.PostAsync("/api/programs/import", Workbook(
            Row(existing, major: "Law", fee: 7000m), Row(created), Row(created, major: "Law", advance: 9000m)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<ImportResult>(ProgramsTests.Json))!;
        Assert.Equal((2, 0, 1), (result.Created, result.Updated, result.Skipped));

        using var list = JsonDocument.Parse(await staff.GetStringAsync($"/api/programs?university={universityId}"));
        Assert.Equal(2, list.RootElement.GetProperty("total").GetInt32());
        Assert.Contains(list.RootElement.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetGuid() == kept.Id);
        using var search = JsonDocument.Parse(await staff.GetStringAsync($"/api/programs?search={Uri.EscapeDataString(created)}"));
        Assert.Equal(1, search.RootElement.GetProperty("total").GetInt32());
        Assert.Equal("Istanbul", search.RootElement.GetProperty("items")[0].GetProperty("city").GetString());

        // Importing the same file again changes nothing.
        var again = await PreviewAsync(staff, Workbook(Row(existing, major: "Law", fee: 7000m), Row(created)));
        Assert.All(again.Rows, r => Assert.Equal("unchanged", r.Action));
    }

    [Fact]
    public async Task Import_skips_error_rows_and_reports_counts()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var name = NewName();
        var response = await staff.PostAsync("/api/programs/import", Workbook(
            Row(name), Row(name, major: "Law", fee: 0m), Row(name, major: "Law", thesis: "Yes")));
        var result = (await response.Content.ReadFromJsonAsync<ImportResult>(ProgramsTests.Json))!;
        Assert.Equal((1, 0, 2), (result.Created, result.Updated, result.Skipped));
    }

    [Fact]
    public async Task Text_too_long_for_the_database_is_a_row_error_not_a_failed_import()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var name = NewName();
        var longNote = Row(name, major: "Law");
        longNote[13] = new string('x', 301);                     // Fees note: 300
        var longCountry = Row(name + " B", major: "Law");
        longCountry[1] = new string('x', 101);                   // Country: 100
        var longCity = Row(name + " C", major: "Law");
        longCity[2] = new string('x', 101);                      // City: 100
        var longUniversity = Row(new string('U', 201));          // University: 200

        var preview = await PreviewAsync(staff, Workbook(Row(name), longNote, longCountry, longCity, longUniversity));
        Assert.Equal((1, 4), (preview.New, preview.Errors));
        Assert.All(preview.Rows.Skip(1), r => Assert.Contains("at most", r.Error));

        var response = await staff.PostAsync("/api/programs/import",
            Workbook(Row(name), longNote, longCountry, longCity, longUniversity));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<ImportResult>(ProgramsTests.Json))!;
        Assert.Equal((1, 0, 4), (result.Created, result.Updated, result.Skipped));
    }

    [Fact]
    public async Task Non_excel_and_oversized_files_are_refused()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var notExcel = await staff.PostAsync("/api/programs/import/preview", File("%PDF-1.4"u8.ToArray(), "application/pdf", "x.pdf"));
        Assert.Equal(HttpStatusCode.BadRequest, notExcel.StatusCode);
        Assert.Equal("bad_file", await CodeAsync(notExcel));

        var tooBig = await staff.PostAsync("/api/programs/import/preview", File(new byte[5 * 1024 * 1024 + 1]));
        Assert.Equal("too_big", await CodeAsync(tooBig));

        var rows = Enumerable.Range(0, 5001).Select(i => Row("U", major: $"M{i}")).ToArray();
        var tooMany = await staff.PostAsync("/api/programs/import/preview", Workbook(rows));
        Assert.Equal("too_many_rows", await CodeAsync(tooMany));

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/programs/template.xlsx")).StatusCode);
    }

    [Fact]
    public async Task Import_works_when_two_universities_differ_only_by_case()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var name = NewName();
        Assert.Equal(HttpStatusCode.Created, (await staff.PostAsJsonAsync("/api/universities", new { name, country = "Turkey" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await staff.PostAsJsonAsync("/api/universities", new { name = name.ToUpperInvariant(), country = "Turkey" })).StatusCode);

        var response = await staff.PostAsync("/api/programs/import", Workbook(Row(name)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<ImportResult>(ProgramsTests.Json))!;
        Assert.Equal(1, result.Created);
    }

    [Fact]
    public async Task Logos_are_served_with_nosniff()
    {
        var staff = await factory.NewCatalogKeeperAsync();
        var universityId = await ProgramsTests.UniversityAsync(staff);
        await staff.PutAsync($"/api/universities/{universityId}/logo", LogoTests.Image(LogoTests.Png));
        var logo = await staff.GetAsync($"/api/universities/{universityId}/logo");
        Assert.Equal("nosniff", logo.Headers.GetValues("X-Content-Type-Options").Single());
    }
}
