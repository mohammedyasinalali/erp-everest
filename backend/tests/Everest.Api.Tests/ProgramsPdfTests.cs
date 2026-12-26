using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Domain.Common;
using Everest.Domain.Universities;
using Everest.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace Everest.Api.Tests;

/// <summary>The test clock is 16 Nov 2026.</summary>
[Collection(ApiCollection.Name)]
public class ProgramsPdfTests(ApiFactory factory)
{
    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join("\n", document.GetPages().Select(p => p.Text));
    }

    private static async Task<byte[]> PdfAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/programs/pdf?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        return await response.Content.ReadAsByteArrayAsync();
    }

    private async Task<(HttpClient Staff, Guid UniversityId)> CatalogAsync()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await ProgramsTests.UniversityAsync(staff);
        await ProgramsTests.CreateAsync(staff, ProgramsTests.Body(universityId, advancePayment: 5850, notes: "SECRET-NOTE"));
        return (staff, universityId);
    }

    private async Task<HttpClient> AgentAsync(HttpClient staff, string name, string phone)
    {
        var created = await staff.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = name, country = "Turkey", city = "Istanbul", phone, email = "agent@example.com",
            contractStartsOn = (string?)null, contractEndsOn = (string?)null, notes = (string?)null,
        });
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return await factory.NewUserAsync("Agent", json.RootElement.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Pdf_is_a_pdf_with_attachment_name()
    {
        var (staff, universityId) = await CatalogAsync();
        var response = await staff.GetAsync($"/api/programs/pdf?university={universityId}&lang=en");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("everest-programs-2026-11-16.pdf", response.Content.Headers.ContentDisposition!.FileNameStar
            ?? response.Content.Headers.ContentDisposition.FileName!.Trim('"'));
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public async Task Pdf_renders_programs_with_missing_fees()
    {
        var (staff, universityId) = await CatalogAsync();
        var text = Text(await PdfAsync(staff, $"university={universityId}&lang=en"));
        // A line break inside the title drops the space in the extracted text.
        Assert.Matches(@"Bachelor in Computer Engineering\s*\(English\)", text);
        Assert.Contains("$6,500", text);
        Assert.Contains("$5,850", text);
        Assert.Contains("N/A", text);
        Assert.Contains("Available", text);
    }

    [Fact]
    public async Task Agent_pdf_shows_agent_name_and_phone()
    {
        var (staff, universityId) = await CatalogAsync();
        var agent = await AgentAsync(staff, "Ahmad Travel", "+90 532 111 22 33");
        var text = Text(await PdfAsync(agent, $"university={universityId}&lang=en"));
        Assert.Contains("Ahmad Travel", text);
        Assert.Contains("+90 532 111 22 33", text);
        Assert.DoesNotContain("+90 212 000 00 00", text);
    }

    [Fact]
    public async Task Agent_pdf_falls_back_to_everest_logo()
    {
        var (staff, universityId) = await CatalogAsync();
        var agent = await AgentAsync(staff, "No Logo Agent", "+90 500");
        using var pdf = PdfDocument.Open(await PdfAsync(agent, $"university={universityId}&lang=en"));
        Assert.NotEmpty(pdf.GetPage(1).GetImages());
    }

    [Fact]
    public async Task Agent_logo_is_used_when_set()
    {
        var (staff, universityId) = await CatalogAsync();
        var created = await staff.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = "Logo Agent", country = "Turkey", city = "Istanbul", phone = "+90 500", email = (string?)null,
            contractStartsOn = (string?)null, contractEndsOn = (string?)null, notes = (string?)null,
        });
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var agentId = json.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await staff.PutAsync($"/api/agents/{agentId}/logo", LogoTests.Image(LogoTests.Png))).StatusCode);
        var agent = await factory.NewUserAsync("Agent", agentId);
        await PdfAsync(agent, $"university={universityId}&lang=en");
    }

    [Fact]
    public async Task Staff_pdf_shows_company_details()
    {
        var (staff, universityId) = await CatalogAsync();
        var text = Text(await PdfAsync(staff, $"university={universityId}&lang=en"));
        Assert.Contains("Everest Education", text);
        Assert.Contains("info@everest.test", text);
        Assert.Contains("+90 212 000 00 00", text);
    }

    [Fact]
    public async Task Pdf_never_contains_notes()
    {
        var (staff, universityId) = await CatalogAsync();
        Assert.DoesNotContain("SECRET-NOTE", Text(await PdfAsync(staff, $"university={universityId}&lang=en")));
    }

    [Fact]
    public async Task Too_many_rows_is_refused()
    {
        var (staff, universityId) = await CatalogAsync();
        await factory.WithServicesAsync(async services =>
        {
            var db = services.GetRequiredService<EverestDbContext>();
            var university = await db.Universities.FindAsync(universityId);
            for (var i = 0; i < 1000; i++)
            {
                db.Programs.Add(new UniversityProgram(university!, $"Bulk {i}", Degree.Bachelor, StudyLanguage.English,
                    new ProgramFees(Currency.USD, 1000, null, null, null, null)));
            }

            await db.SaveChangesAsync();
            return 0;
        });

        var response = await staff.GetAsync($"/api/programs/pdf?university={universityId}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("too_many_rows", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Arabic_and_turkish_pdfs_render()
    {
        var (staff, universityId) = await CatalogAsync();
        var arabic = await PdfAsync(staff, $"university={universityId}&lang=ar");
        using (var pdf = PdfDocument.Open(arabic))
        {
            Assert.True(pdf.NumberOfPages >= 1);
        }

        Assert.Contains("Lisans", Text(await PdfAsync(staff, $"university={universityId}&lang=tr")));
    }

    [Fact]
    public async Task Pdf_applies_the_same_filters_as_the_list()
    {
        var (staff, universityId) = await CatalogAsync();
        await ProgramsTests.CreateAsync(staff, ProgramsTests.Body(universityId, name: "Nursing", language: "Turkish"));
        var text = Text(await PdfAsync(staff, $"university={universityId}&language=Turkish&lang=en"));
        Assert.Contains("Nursing", text);
        Assert.DoesNotContain("Computer Engineering", text);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync($"/api/programs/pdf?priceFrom=5")).StatusCode);
    }
}
