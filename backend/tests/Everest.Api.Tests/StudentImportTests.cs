using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClosedXML.Excel;
using Everest.Api.Imports;
using Everest.Api.Students;

namespace Everest.Api.Tests;

/// <summary>
/// Importing the STUDENTS sheet of the old YEARLY_STUDENT_DATA file: match by code and passport first, set conflicts
/// aside, never replace what's on file, and never import the same file twice. All names and numbers are made up.
/// </summary>
[Collection(ApiCollection.Name)]
public class StudentImportTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly string[] Header = ["Passport Key", "Student ID", "Passport Number", "Student Name", "Birth Date", "Nationality"];

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(expected == response.StatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    /// <summary>Like the owner's files: a title line, then the column titles, then the rows.</summary>
    private static byte[] Workbook(params object?[][] rows)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("STUDENTS");
        sheet.Cell(1, 1).Value = "Everest — students";
        for (var c = 0; c < Header.Length; c++)
        {
            sheet.Cell(2, c + 1).Value = Header[c];
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 3, c + 1).Value = rows[r][c] switch
                {
                    null => Blank.Value,
                    DateTime d => d,
                    double n => n,
                    var v => v.ToString(),
                };
            }
        }

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static MultipartFormDataContent Form(byte[] bytes, string name = "YEARLY_STUDENT_DATA.xlsx")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        return new MultipartFormDataContent { { file, "file", name } };
    }

    /// <summary>A made-up old ID and passport, unique per test run.</summary>
    private static (string Id, string Passport) Fresh()
    {
        var n = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return ($"ST-{n}", $"N{n}");
    }

    private static object?[] Row(string id, string? passport, string? name, object? birth = null, string? nationality = "سوريا") =>
        [passport, id, passport, name, birth, nationality];

    [Fact]
    public async Task Preview_shows_what_will_happen_and_the_import_does_exactly_that()
    {
        var ceo = await factory.AdminAsync();
        var (id1, passport1) = Fresh();
        var (id2, _) = Fresh();
        var (id3, passport3) = Fresh();
        var (id4, _) = Fresh();
        var (id5, passport5) = Fresh();
        var bytes = Workbook(
            Row(id1, passport1, "سامي الخطيب", new DateTime(2004, 3, 14)),
            Row(id2, null, "ليان حداد", "14/03/2005", nationality: "Jordanian"),
            Row(id3, passport3, "كريم نصر", nationality: "Atlantis"),
            Row(id4, null, null),
            Row(id1, null, "سامي مكرر"),
            Row(id5, passport5, "رنا يوسف", "not a date"));

        var preview = await ReadAsync<ImportPreview>(await ceo.PostAsync("/api/imports/students/preview", Form(bytes)));
        Assert.Equal("STUDENTS", preview.Sheet);
        Assert.Equal((2, 0, 0, 4), (preview.New, preview.Matched, preview.AlreadyImported, preview.Review));
        Assert.Null(preview.ImportedBefore);
        Assert.Equal(
            ["unknown_country", "missing_name", "duplicate_in_file", "bad_date"],
            preview.Rows.Where(r => r.Outcome == ImportOutcome.Review).Select(r => r.Reason));
        Assert.Equal(3, preview.Rows[0].Row); // rows numbered as Excel shows them

        var done = await ReadAsync<ImportBatchDetail>(await ceo.PostAsync("/api/imports/students", Form(bytes)), HttpStatusCode.Created);
        Assert.Equal((2, 0, 4), (done.Batch.Created, done.Batch.Matched, done.Batch.Review));
        var setAside = done.ReviewRows.Single(r => r.Reason == "unknown_country");
        Assert.Equal(5, setAside.Row);
        Assert.Equal("Atlantis", setAside.Values["Nationality"]);
        Assert.Equal(id3, setAside.LegacyCode);

        // The new students carry their old ID, their passport (issued by the nationality's country) and birth date.
        var found = (await ceo.GetFromJsonAsync<List<StudentListItem>>($"/api/students?search={id1}", Json))!;
        var sami = await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{Assert.Single(found).Id}"));
        Assert.Equal(id1, sami.LegacyCode);
        Assert.Equal("SY", sami.PassportCountry);
        Assert.Equal(new DateOnly(2004, 3, 14), sami.BirthDate);
        Assert.StartsWith("STU-", sami.Code);
        var lian = (await ceo.GetFromJsonAsync<List<StudentListItem>>($"/api/students?search={id2}", Json))!;
        Assert.Equal(new DateOnly(2005, 3, 14), (await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{Assert.Single(lian).Id}"))).BirthDate);

        Assert.Contains((await ceo.GetFromJsonAsync<List<ImportBatchRow>>("/api/imports", Json))!, b => b.Id == done.Batch.Id);
    }

    [Fact]
    public async Task The_same_file_is_never_imported_twice_and_its_students_never_doubled()
    {
        var ceo = await factory.AdminAsync();
        var (id, passport) = Fresh();
        var bytes = Workbook(Row(id, passport, "مازن العلي"));
        await ReadAsync<ImportBatchDetail>(await ceo.PostAsync("/api/imports/students", Form(bytes)), HttpStatusCode.Created);

        var preview = await ReadAsync<ImportPreview>(await ceo.PostAsync("/api/imports/students/preview", Form(bytes)));
        Assert.NotNull(preview.ImportedBefore);
        var again = await ceo.PostAsync("/api/imports/students", Form(bytes));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("already_imported", await CodeAsync(again));

        // A newer file with the same student: nothing doubled; a changed name is set aside, not written over.
        var (other, otherPassport) = Fresh();
        var newer = Workbook(Row(id, passport, "مازن العلي"), Row(other, otherPassport, "هادي"), Row(other + "X", null, "x"));
        var next = await ReadAsync<ImportPreview>(await ceo.PostAsync("/api/imports/students/preview", Form(newer)));
        Assert.Equal(ImportOutcome.AlreadyImported, next.Rows[0].Outcome);
        Assert.StartsWith("STU-", next.Rows[0].StudentCode);

        var renamed = Workbook(Row(id, passport, "مازن الحسن"));
        var changed = await ReadAsync<ImportPreview>(await ceo.PostAsync("/api/imports/students/preview", Form(renamed)));
        Assert.Equal("differs_from_imported", Assert.Single(changed.Rows).Reason);
        Assert.Single((await ceo.GetFromJsonAsync<List<StudentListItem>>($"/api/students?search={id}", Json))!);
    }

    [Fact]
    public async Task A_student_already_on_file_is_matched_by_passport_and_only_their_blanks_are_filled()
    {
        var ceo = await factory.AdminAsync();
        var admissions = await factory.NewAgentsStaffAsync();
        var (id, passport) = Fresh();
        var onFile = await ReadAsync<StudentProfile>(await admissions.PostAsJsonAsync("/api/students", new
        {
            firstName = "وعد", lastName = "الشامي", nationality = "سوريا", passportNumber = passport, passportCountry = "SY", phone = "+90 1",
        }), HttpStatusCode.Created);

        var (otherId, _) = Fresh();
        var (takenId, takenPassport) = Fresh();
        await ReadAsync<ImportBatchDetail>(
            await ceo.PostAsync("/api/imports/students", Form(Workbook(Row(takenId, takenPassport, "جود")))), HttpStatusCode.Created);

        var bytes = Workbook(
            Row(id, passport.ToLowerInvariant(), "وعد  الشامي", new DateTime(2003, 1, 2)),
            Row(otherId, takenPassport, "جود"));
        var preview = await ReadAsync<ImportPreview>(await ceo.PostAsync("/api/imports/students/preview", Form(bytes)));
        Assert.Equal(ImportOutcome.Matched, preview.Rows[0].Outcome);
        Assert.Equal(onFile.Code, preview.Rows[0].StudentCode);
        Assert.Equal("passport_taken", preview.Rows[1].Reason);

        await ReadAsync<ImportBatchDetail>(await ceo.PostAsync("/api/imports/students", Form(bytes)), HttpStatusCode.Created);
        var after = await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{onFile.Id}"));
        Assert.Equal(id, after.LegacyCode);
        Assert.Equal("وعد الشامي", after.FullName);
        Assert.Equal("+90 1", after.Phone);
        Assert.Equal(new DateOnly(2003, 1, 2), after.BirthDate);

        // Same passport, another name: a person decides.
        var (thirdId, thirdPassport) = Fresh();
        await admissions.PostAsJsonAsync("/api/students", new { firstName = "سلمى", lastName = "الحسن", passportNumber = thirdPassport, passportCountry = "SY" });
        var differs = await ReadAsync<ImportPreview>(
            await ceo.PostAsync("/api/imports/students/preview", Form(Workbook(Row(thirdId, thirdPassport, "سلوى")))));
        Assert.Equal("name_differs", Assert.Single(differs.Rows).Reason);
    }

    [Fact]
    public async Task Files_that_are_not_the_students_sheet_are_refused()
    {
        var ceo = await factory.AdminAsync();
        var notExcel = await ceo.PostAsync("/api/imports/students/preview", Form("hello"u8.ToArray(), "x.xlsx"));
        Assert.Equal(HttpStatusCode.BadRequest, notExcel.StatusCode);
        Assert.Equal("bad_file", await CodeAsync(notExcel));

        using var book = new XLWorkbook();
        book.AddWorksheet("All Applications").Cell(1, 1).Value = "Student Name";
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        var wrongSheet = await ceo.PostAsync("/api/imports/students/preview", Form(stream.ToArray()));
        Assert.Equal("sheet_missing", await CodeAsync(wrongSheet));

        var noId = await ceo.PostAsync("/api/imports/students/preview", Form(SheetWith("Student Name")));
        Assert.Equal("columns_missing", await CodeAsync(noId));
    }

    [Fact]
    public async Task Only_the_ceo_and_deputy_import()
    {
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync("/api/imports")).StatusCode);
        var manager = await factory.NewUserAsync("Staff", position: "ArabMarketManager");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/imports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await manager.PostAsync("/api/imports/students/preview", Form(Workbook()))).StatusCode);
    }

    private static byte[] SheetWith(params string[] titles)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Students");
        for (var c = 0; c < titles.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = titles[c];
        }

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }
}
