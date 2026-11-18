using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Agents;
using Everest.Api.Startup;
using Everest.Domain.Agents;
using Everest.Domain.Students;

namespace Everest.Api.Tests;

/// <summary>The development demo data loads and shows what the mockups show.</summary>
public class DemoDataTests(DemoApiFactory factory) : IClassFixture<DemoApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Demo_data_matches_the_mockups()
    {
        var admin = await factory.AdminAsync();
        var agents = (await admin.GetFromJsonAsync<List<AgentListItem>>("/api/agents", Json))!;

        Assert.Equal(6, agents.Count);
        var ahmad = Assert.Single(agents, a => a.FullName == "أحمد العلي");
        // Yusuf (1 Oct) and Layan (1 Nov) never uploaded; Rahaf's receipt was rejected.
        Assert.Equal(3, ahmad.MissingReceipts);
        Assert.Equal(1, ahmad.PendingReview);
        Assert.Equal(AgentStatus.Suspended, Assert.Single(agents, a => a.FullName == "خالد العمر").Status);

        var installments = (await admin.GetFromJsonAsync<List<AgentInstallmentRow>>(
            $"/api/agents/{ahmad.Id}/installments", Json))!;
        Assert.Contains(installments, i => i.Status == InstallmentStatus.Rejected && i.LatestReceipt!.RejectionReason == "الصورة مو واضحة");
        foreach (var file in installments.Where(i => i.LatestReceipt is not null).Select(i => i.LatestReceipt!.File))
        {
            Assert.True((await admin.GetAsync($"/api/files/{file.Id}")).IsSuccessStatusCode);
        }

        var docs = (await admin.GetFromJsonAsync<AgentDocumentsResponse>($"/api/agents/{ahmad.Id}/documents", Json))!;
        Assert.Equal([AgentDocumentType.BankDetails], docs.MissingRequired);

        // Ahmad's demo login works.
        await factory.SignInAsync(DemoDataSeeder.DemoAgentEmail, DemoDataSeeder.DemoAgentPassword);
    }
}
