using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Programs;
using Everest.Domain.Universities;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class ProgramsTests(ApiFactory factory)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    internal static async Task<Guid> UniversityAsync(HttpClient staff, string? city = "Istanbul", string country = "Turkey")
    {
        var created = await staff.PostAsJsonAsync("/api/universities", new { name = $"Uni {Guid.NewGuid():N}", country, city });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    internal static object Body(
        Guid universityId,
        string name = "Computer Engineering",
        string degree = "Bachelor",
        string language = "English",
        string currency = "USD",
        decimal annualFee = 6500,
        decimal? advancePayment = null,
        bool? thesis = null,
        bool distance = false,
        bool evening = false,
        string status = "Available",
        string? notes = null,
        decimal? durationYears = 4m) => new
        {
            universityId, name, faculty = "Engineering", degree, language, languageNote = (string?)null, currency,
            annualFee, advancePayment, prepSchool = (decimal?)null, deposit = (decimal?)null, feesNote = (string?)null,
            thesis, distance, evening, status, durationYears, academicYear = "2026-2027", notes,
        };

    internal static async Task<ProgramRow> CreateAsync(HttpClient staff, object body)
    {
        var response = await staff.PostAsJsonAsync("/api/programs", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProgramRow>(Json))!;
    }

    private static async Task<ProgramPage> ListAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/programs?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProgramPage>(Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [Fact]
    public async Task A_huge_page_number_is_an_empty_page_not_an_error()
    {
        var staff = await factory.NewMarketManagerAsync();
        var response = await staff.GetAsync("/api/programs?page=2147483647");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = (await response.Content.ReadFromJsonAsync<ProgramPage>(Json))!;
        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task Staff_create_edit_and_delete_a_program()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await UniversityAsync(staff);
        var program = await CreateAsync(staff, Body(universityId, advancePayment: 5850, notes: "call before"));
        Assert.Equal("Computer Engineering", program.Name);
        Assert.Equal(5850, program.AdvancePayment);
        Assert.Equal("call before", program.Notes);

        var edited = await staff.PutAsJsonAsync($"/api/programs/{program.Id}",
            Body(universityId, degree: "Master", thesis: true, status: "QuotaFull"));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var row = (await edited.Content.ReadFromJsonAsync<ProgramRow>(Json))!;
        Assert.Equal(Degree.Master, row.Degree);
        Assert.True(row.Thesis);
        Assert.Equal(ProgramStatus.QuotaFull, row.Status);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await staff.PutAsJsonAsync($"/api/programs/{program.Id}", Body(universityId, thesis: true))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await staff.PostAsJsonAsync("/api/programs", Body(universityId, annualFee: 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await staff.PostAsJsonAsync("/api/programs", Body(Guid.NewGuid()))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await staff.DeleteAsync($"/api/programs/{program.Id}")).StatusCode);
        Assert.Equal(0, (await ListAsync(staff, $"university={universityId}")).Total);
    }

    [Fact]
    public async Task Duplicate_program_is_a_conflict()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await UniversityAsync(staff);
        await CreateAsync(staff, Body(universityId));

        var duplicate = await staff.PostAsJsonAsync("/api/programs", Body(universityId, name: "computer engineering "));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("duplicate_program", await CodeAsync(duplicate));
        await CreateAsync(staff, Body(universityId, language: "Turkish"));
    }

    [Fact]
    public async Task Filters_combine()
    {
        var staff = await factory.NewMarketManagerAsync();
        var istanbul = await UniversityAsync(staff);
        var ankara = await UniversityAsync(staff, city: "Ankara");
        var match = await CreateAsync(staff, Body(istanbul));
        await CreateAsync(staff, Body(istanbul, language: "Turkish"));
        await CreateAsync(staff, Body(istanbul, name: "Law", degree: "Master", thesis: false));
        await CreateAsync(staff, Body(ankara));
        await CreateAsync(staff, Body(istanbul, name: "Nursing", evening: true));

        var page = await ListAsync(staff,
            $"university={istanbul}&university={ankara}&degree=Bachelor&language=English&city=Istanbul&evening=false");
        Assert.Equal([match.Id], page.Items.Select(i => i.Id));

        Assert.Equal(2, (await ListAsync(staff, $"university={istanbul}&university={ankara}&major=Computer%20Engineering&language=English")).Total);
        Assert.Equal(1, (await ListAsync(staff, $"university={istanbul}&thesis=false")).Total);
        Assert.Equal(1, (await ListAsync(staff, $"university={istanbul}&evening=true")).Total);
        Assert.Equal(4, (await ListAsync(staff, $"university={istanbul}&status=Available")).Total);
    }

    [Fact]
    public async Task Search_matches_major_and_university()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await UniversityAsync(staff);
        var tag = Guid.NewGuid().ToString("N")[..8];
        await CreateAsync(staff, Body(universityId, name: $"Dentistry {tag}"));

        Assert.Equal(1, (await ListAsync(staff, $"search={tag.ToUpperInvariant()}")).Total);
        Assert.Equal(1, (await ListAsync(staff, $"search=dentistry&university={universityId}")).Total);
    }

    [Fact]
    public async Task Price_range_only_matches_the_chosen_currency()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await UniversityAsync(staff);
        await CreateAsync(staff, Body(universityId, currency: "EUR", annualFee: 5000));
        var usd = await CreateAsync(staff, Body(universityId, language: "Turkish", annualFee: 5500));

        var page = await ListAsync(staff, $"university={universityId}&currency=USD&priceFrom=0&priceTo=6000");
        Assert.Equal([usd.Id], page.Items.Select(i => i.Id));

        var noCurrency = await staff.GetAsync($"/api/programs?university={universityId}&priceFrom=100");
        Assert.Equal(HttpStatusCode.BadRequest, noCurrency.StatusCode);
        Assert.Equal("currency_required", await CodeAsync(noCurrency));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await staff.GetAsync($"/api/programs?currency=USD&priceFrom=7000&priceTo=6000")).StatusCode);
    }

    [Fact]
    public async Task Price_range_uses_advance_payment_when_set()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await UniversityAsync(staff);
        await CreateAsync(staff, Body(universityId, annualFee: 6500, advancePayment: 5850));

        Assert.Equal(1, (await ListAsync(staff, $"university={universityId}&currency=USD&priceTo=6000")).Total);
        Assert.Equal(0, (await ListAsync(staff, $"university={universityId}&currency=USD&priceFrom=6000")).Total);
    }

    [Fact]
    public async Task Paging_returns_50_and_the_total()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await UniversityAsync(staff);
        for (var i = 0; i < 55; i++)
        {
            await CreateAsync(staff, Body(universityId, name: $"Major {i:00}"));
        }

        var first = await ListAsync(staff, $"university={universityId}");
        Assert.Equal(55, first.Total);
        Assert.Equal(50, first.Items.Count);
        Assert.Equal("Major 00", first.Items[0].Name);
        var second = await ListAsync(staff, $"university={universityId}&page=2");
        Assert.Equal(5, second.Items.Count);
        Assert.Equal("Major 54", second.Items[^1].Name);
    }

    [Fact]
    public async Task Agents_see_programs_but_not_notes_and_cannot_edit()
    {
        var staff = await factory.NewMarketManagerAsync();
        var universityId = await UniversityAsync(staff);
        var program = await CreateAsync(staff, Body(universityId, notes: "internal only"));
        using var agentJson = JsonDocument.Parse(await (await staff.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = "وكيل", country = "Turkey", city = "Istanbul", phone = "+90 500", email = (string?)null,
            contractStartsOn = (string?)null, contractEndsOn = (string?)null, notes = (string?)null,
        })).Content.ReadAsStringAsync());
        var agent = await factory.NewUserAsync("Agent", agentJson.RootElement.GetProperty("id").GetGuid());

        var row = Assert.Single((await ListAsync(agent, $"university={universityId}")).Items);
        Assert.Equal(program.Id, row.Id);
        Assert.Null(row.Notes);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsJsonAsync("/api/programs", Body(universityId))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.DeleteAsync($"/api/programs/{program.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/programs/filters")).StatusCode);
    }

    [Fact]
    public async Task Filter_options_list_only_values_in_use()
    {
        var staff = await factory.NewMarketManagerAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var unused = await UniversityAsync(staff, city: $"Nowhere {tag}");
        var used = await UniversityAsync(staff, city: $"Bursa {tag}");
        await CreateAsync(staff, Body(used, name: $"Aviation {tag}", degree: "PhD"));

        var response = await staff.GetAsync("/api/programs/filters");
        var options = (await response.Content.ReadFromJsonAsync<ProgramFilterOptions>(Json))!;
        Assert.Contains($"Aviation {tag}", options.Majors);
        Assert.Contains($"Bursa {tag}", options.Cities);
        Assert.DoesNotContain($"Nowhere {tag}", options.Cities);
        Assert.Contains(options.Universities, u => u.Id == used);
        Assert.DoesNotContain(options.Universities, u => u.Id == unused);
        Assert.Contains(Degree.PhD, options.Degrees);
    }
}
