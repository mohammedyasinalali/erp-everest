using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Everest.Api.Agents;
using Everest.Domain.Students;

namespace Everest.Api.Tests;

/// <summary>Crafted input gets a 400, never a 500 or odd data in the database.</summary>
[Collection(ApiCollection.Name)]
public class InputValidationTests(ApiFactory factory)
{
    private static MultipartFormDataContent Receipt(string currency, string paidOn = "2026-11-14", byte[]? bytes = null)
    {
        var file = new ByteArrayContent(bytes ?? "%PDF-1.4 bank receipt"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent
        {
            { new StringContent(paidOn), "paidOn" },
            { new StringContent("1600"), "amount" },
            { new StringContent(currency), "currency" },
            { file, "file", "decont.pdf" },
        };
    }

    private async Task<(HttpClient Agent, Guid InstallmentId)> AgentWithOpenInstallmentAsync()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        var rows = await agent.GetFromJsonAsync<List<AgentInstallmentRow>>("/api/portal/installments", ProgramsTests.Json);
        return (agent, rows!.First(r => r.Status == InstallmentStatus.AwaitingReceipt).Id);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("GBP")]
    public async Task Unknown_currency_in_a_form_is_refused(string currency)
    {
        var (agent, installment) = await AgentWithOpenInstallmentAsync();
        var response = await agent.PostAsync($"/api/portal/installments/{installment}/receipt", Receipt(currency));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Enum_numbers_in_json_are_refused()
    {
        var staff = await factory.NewUserAsync("Staff");
        // 99 is no department.
        var response = await staff.PostAsJsonAsync("/api/tasks", new
        {
            title = "x", department = 99, priority = "Normal", requiresApproval = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Nul_characters_are_refused_in_json_forms_and_queries()
    {
        var staff = await factory.NewUserAsync("Staff");

        var json = new StringContent("""{"title":"a\u0000b","department":"Agents","priority":"Normal","requiresApproval":false}""",
            Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsync("/api/tasks", json)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync("/api/search?q=ab%00cd")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync("/api/students?search=ab%00cd")).StatusCode);

        var (agent, installment) = await AgentWithOpenInstallmentAsync();
        var form = Receipt("USD", paidOn: "2026-11-14\0");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await agent.PostAsync($"/api/portal/installments/{installment}/receipt", form)).StatusCode);
    }

    [Fact]
    public async Task A_receipt_whose_content_is_not_a_pdf_is_refused()
    {
        var (agent, installment) = await AgentWithOpenInstallmentAsync();
        var fake = Receipt("USD", bytes: "<html><script>alert(1)</script></html>"u8.ToArray());
        var response = await agent.PostAsync($"/api/portal/installments/{installment}/receipt", fake);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("doesn't match its type", await response.Content.ReadAsStringAsync());
    }
}
