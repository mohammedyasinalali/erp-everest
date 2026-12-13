using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Agents;
using Everest.Api.Common;
using Everest.Api.Portal;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class PortalTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly byte[] Pdf = "%PDF-1.4 bank receipt"u8.ToArray();

    private static async Task<T> GetAsync<T>(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static MultipartFormDataContent Receipt(
        string paidOn = "2026-11-14", string amount = "1600", string currency = "USD",
        byte[]? bytes = null, string contentType = "application/pdf")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(paidOn), "paidOn" },
            { new StringContent(amount), "amount" },
            { new StringContent(currency), "currency" },
        };
        if (bytes is not null)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(file, "file", "decont.pdf");
        }

        return form;
    }

    private async Task<(AgentScenario Scenario, HttpClient Agent, List<AgentInstallmentRow> Installments)> AgentAsync()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        var installments = await GetAsync<List<AgentInstallmentRow>>(agent, "/api/portal/installments");
        return (scenario, agent, installments);
    }

    [Fact]
    public async Task Portal_is_for_agents_only()
    {
        var staff = await factory.NewUserAsync("Staff");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/portal/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.AdminAsync()).GetAsync("/api/portal/installments")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/portal/summary")).StatusCode);
    }

    [Fact]
    public async Task Agent_sees_only_their_own_students()
    {
        var (mine, agent, installments) = await AgentAsync();
        var other = await AgentScenario.CreateAsync(factory);
        var otherRows = await GetAsync<List<AgentInstallmentRow>>(await factory.AdminAsync(), $"/api/agents/{other.AgentId}/installments");

        Assert.Equal(5, installments.Count);
        Assert.DoesNotContain(installments, i => otherRows.Any(o => o.Id == i.Id));

        // Uploading to another agent's installment looks like it doesn't exist.
        var foreign = otherRows.Single(r => r.Status == InstallmentStatus.AwaitingReceipt);
        var response = await agent.PostAsync($"/api/portal/installments/{foreign.Id}/receipt", Receipt(bytes: Pdf));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync($"/api/files/{other.PendingReceiptFileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"/api/files/{mine.PendingReceiptFileId}")).StatusCode);
    }

    [Fact]
    public async Task Summary_matches_what_staff_see()
    {
        var (scenario, agent, _) = await AgentAsync();
        var summary = await GetAsync<PortalSummary>(agent, "/api/portal/summary");
        var profile = await GetAsync<AgentProfile>(await factory.AdminAsync(), $"/api/agents/{scenario.AgentId}");

        Assert.Equal(scenario.AgentName, summary.FullName);
        Assert.Equal(profile.MissingReceipts, summary.MissingReceipts);
        Assert.Equal(2, summary.MissingReceipts);
        Assert.Equal(1, summary.PendingReview);
        Assert.Equal(3, summary.DueCommissionCount);
        Assert.Equal(profile.CommissionsDue, summary.CommissionsDue);
        Assert.Equal(4, summary.StudentCount);
        Assert.Equal(1, summary.NewStudentsThisMonth);
        Assert.Equal(2, summary.MissingDocuments); // ID and bank details
    }

    [Fact]
    public async Task Agent_uploads_a_receipt_and_staff_confirm_it()
    {
        var (scenario, agent, installments) = await AgentAsync();
        var yusuf = installments.Single(i => i.Status == InstallmentStatus.AwaitingReceipt);

        var upload = await agent.PostAsync($"/api/portal/installments/{yusuf.Id}/receipt", Receipt(bytes: Pdf));
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var row = (await upload.Content.ReadFromJsonAsync<AgentInstallmentRow>(Json))!;
        Assert.Equal(InstallmentStatus.PendingReview, row.Status);
        Assert.Equal(new MoneyDto(1600, Currency.USD), row.LatestReceipt!.AmountPaid);
        Assert.Equal(new DateOnly(2026, 11, 14), row.LatestReceipt.PaidOn);
        Assert.Equal(Pdf, await (await agent.GetAsync($"/api/files/{row.LatestReceipt.File!.Id}")).Content.ReadAsByteArrayAsync());

        // Staff see it waiting for review, and confirm it.
        var admin = await factory.AdminAsync();
        var staffView = await GetAsync<List<AgentInstallmentRow>>(admin, $"/api/agents/{scenario.AgentId}/installments");
        Assert.Equal(InstallmentStatus.PendingReview, staffView.Single(i => i.Id == yusuf.Id).Status);
        (await admin.PostAsync($"/api/receipts/{row.LatestReceipt.Id}/confirm", null)).EnsureSuccessStatusCode();

        var after = await GetAsync<List<AgentInstallmentRow>>(agent, "/api/portal/installments");
        Assert.Equal(InstallmentStatus.Confirmed, after.Single(i => i.Id == yusuf.Id).Status);
        Assert.Equal(1, (await GetAsync<PortalSummary>(agent, "/api/portal/summary")).MissingReceipts);
    }

    [Fact]
    public async Task Rejected_receipt_can_be_uploaded_again()
    {
        var (_, agent, installments) = await AgentAsync();
        var rahaf = installments.Single(i => i.Status == InstallmentStatus.Rejected);

        var upload = await agent.PostAsync(
            $"/api/portal/installments/{rahaf.Id}/receipt", Receipt(paidOn: "2026-10-30", amount: "1900", currency: "EUR", bytes: Pdf));

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var row = (await upload.Content.ReadFromJsonAsync<AgentInstallmentRow>(Json))!;
        Assert.Equal(InstallmentStatus.PendingReview, row.Status);
        Assert.Null(row.LatestReceipt!.RejectionReason);
    }

    [Fact]
    public async Task Cannot_upload_while_a_receipt_is_pending_or_confirmed()
    {
        var (_, agent, installments) = await AgentAsync();
        var pending = installments.Single(i => i.Status == InstallmentStatus.PendingReview);
        var confirmed = installments.Single(i => i.Status == InstallmentStatus.Confirmed);

        var a = await agent.PostAsync($"/api/portal/installments/{pending.Id}/receipt", Receipt(bytes: Pdf));
        var b = await agent.PostAsync($"/api/portal/installments/{confirmed.Id}/receipt", Receipt(bytes: Pdf));

        Assert.Equal(HttpStatusCode.Conflict, a.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, b.StatusCode);
        Assert.Contains("receipt_exists", await a.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_details_are_checked()
    {
        var (_, agent, installments) = await AgentAsync();
        var url = $"/api/portal/installments/{installments.Single(i => i.Status == InstallmentStatus.AwaitingReceipt).Id}/receipt";

        var future = await agent.PostAsync(url, Receipt(paidOn: "2026-11-17", bytes: Pdf));
        var zero = await agent.PostAsync(url, Receipt(amount: "0", bytes: Pdf));
        var negative = await agent.PostAsync(url, Receipt(amount: "-5", bytes: Pdf));
        var tooPrecise = await agent.PostAsync(url, Receipt(amount: "1600.555", bytes: Pdf));
        var noFile = await agent.PostAsync(url, Receipt());
        var html = await agent.PostAsync(url, Receipt(bytes: "<html>"u8.ToArray(), contentType: "text/html"));
        var badCurrency = await agent.PostAsync(url, Receipt(currency: "GBP", bytes: Pdf));

        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooPrecise.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noFile.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, html.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badCurrency.StatusCode);

        // Nothing was recorded by the failed attempts.
        var after = await GetAsync<List<AgentInstallmentRow>>(agent, "/api/portal/installments");
        Assert.Equal(InstallmentStatus.AwaitingReceipt, after.Single(i => url.Contains(i.Id.ToString())).Status);

        // Today is fine; so is a decimal amount.
        var ok = await agent.PostAsync(url, Receipt(paidOn: "2026-11-16", amount: "1600.50", bytes: Pdf));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task Agent_can_upload_their_own_papers_but_not_company_ones()
    {
        var (_, agent, _) = await AgentAsync();

        MultipartFormDataContent Doc(string type)
        {
            var file = new ByteArrayContent(Pdf);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            return new MultipartFormDataContent
            {
                { new StringContent(type), "type" },
                { new StringContent("ورقة"), "title" },
                { file, "file", "doc.pdf" },
            };
        }

        Assert.Equal(HttpStatusCode.Created, (await agent.PostAsync("/api/portal/documents", Doc("BankDetails"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.PostAsync("/api/portal/documents", Doc("AgencyContract"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.PostAsync("/api/portal/documents", Doc("PayoutReceipt"))).StatusCode);

        var docs = await GetAsync<AgentDocumentsResponse>(agent, "/api/portal/documents");
        Assert.Equal(2, docs.Documents.Count);
        Assert.Equal([AgentDocumentType.IdentityDocument], docs.MissingRequired);
    }

    [Fact]
    public async Task Commissions_page_numbers()
    {
        var (_, agent, _) = await AgentAsync();
        var page = await GetAsync<PortalCommissions>(agent, "/api/portal/commissions");

        Assert.Equal([new MoneyDto(850, Currency.USD), new MoneyDto(300, Currency.EUR)], page.Due);
        Assert.Equal(3, page.DueCount);
        Assert.Equal([new MoneyDto(400, Currency.USD)], page.PaidSinceStart);
        Assert.Equal(new DateOnly(2026, 9, 1), page.LastPaidOn);
        Assert.Equal([new MoneyDto(400, Currency.USD)], page.LastPayment);
        Assert.Equal(4, page.Rows.Count);
    }

    [Fact]
    public async Task Report_is_the_same_as_staff_see()
    {
        var (scenario, agent, _) = await AgentAsync();
        var mine = await GetAsync<AgentReport>(agent, "/api/portal/report");
        var staff = await GetAsync<AgentReport>(await factory.AdminAsync(), $"/api/agents/{scenario.AgentId}/report");

        Assert.Equal(JsonSerializer.Serialize(staff, Json), JsonSerializer.Serialize(mine, Json));
    }
}
