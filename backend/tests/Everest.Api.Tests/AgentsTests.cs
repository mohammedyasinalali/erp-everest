using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Agents;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class AgentsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<T> GetAsync<T>(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static MoneyDto Usd(decimal amount) => new(amount, Currency.USD);

    private static MoneyDto Eur(decimal amount) => new(amount, Currency.EUR);

    // ── Access ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Only_staff_can_use_the_agents_screens()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agentUser = await factory.NewUserAsync("Agent", scenario.AgentId);
        var staff = await factory.NewUserAsync("Staff");

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/agents")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentUser.GetAsync("/api/agents")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentUser.GetAsync($"/api/agents/{scenario.AgentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await agentUser.PostAsync($"/api/receipts/{scenario.PendingReceiptId}/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/agents")).StatusCode);
    }

    // ── List and summary ─────────────────────────────────────────────────────────

    [Fact]
    public async Task List_row_shows_students_missing_and_pending_receipts_and_due_commissions()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();

        var rows = await GetAsync<List<AgentListItem>>(admin, "/api/agents");
        var row = Assert.Single(rows, r => r.Id == scenario.AgentId);

        Assert.Equal(4, row.StudentCount);
        Assert.Equal(2, row.MissingReceipts);   // Yusuf (never uploaded) + Rahaf (rejected)
        Assert.Equal(1, row.PendingReview);     // Omar
        Assert.Equal([Usd(850), Eur(300)], row.CommissionsDue);
        Assert.Equal(AgentStatus.Active, row.Status);
    }

    [Fact]
    public async Task List_can_be_filtered_and_searched()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var clean = await factory.WithDbAsync(async db =>
        {
            var a = new Agent($"نظيف {Guid.NewGuid():N}", "Jordan", "Amman", "+962 7");
            a.MoveTo(await db.ArabMarketAsync());
            var s = new Agent($"موقوف {Guid.NewGuid():N}", "Iraq", "Baghdad", "+964 7");
            s.MoveTo(await db.ArabMarketAsync());
            s.Suspend();
            db.Agents.AddRange(a, s);
            await db.SaveChangesAsync();
            return (Clean: a.Id, Suspended: s.Id);
        });
        var admin = await factory.AdminAsync();

        var missing = await GetAsync<List<AgentListItem>>(admin, "/api/agents?filter=MissingReceipts");
        Assert.Contains(missing, r => r.Id == scenario.AgentId);
        Assert.DoesNotContain(missing, r => r.Id == clean.Clean);
        Assert.All(missing, r => Assert.True(r.MissingReceipts > 0));

        var suspended = await GetAsync<List<AgentListItem>>(admin, "/api/agents?filter=Suspended");
        Assert.Contains(suspended, r => r.Id == clean.Suspended);
        Assert.All(suspended, r => Assert.Equal(AgentStatus.Suspended, r.Status));

        var active = await GetAsync<List<AgentListItem>>(admin, "/api/agents?filter=Active");
        Assert.DoesNotContain(active, r => r.Id == clean.Suspended);

        var byCity = await GetAsync<List<AgentListItem>>(admin, "/api/agents?search=bagh");
        Assert.Contains(byCity, r => r.Id == clean.Suspended);
        Assert.DoesNotContain(byCity, r => r.Id == clean.Clean);

        var byName = await GetAsync<List<AgentListItem>>(admin, $"/api/agents?search={Uri.EscapeDataString(scenario.AgentName)}");
        Assert.Equal(scenario.AgentId, Assert.Single(byName).Id);

        // An unknown filter is the caller's mistake, not a server error.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/agents?filter=Bogus")).StatusCode);

        // Wildcards in the search box are treated as text, not patterns.
        Assert.Empty(await GetAsync<List<AgentListItem>>(admin, "/api/agents?search=%25%25%25"));
    }

    [Fact]
    public async Task Summary_counts_match_the_list()
    {
        await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();

        var summary = await GetAsync<AgentsSummary>(admin, "/api/agents/summary");
        var rows = await GetAsync<List<AgentListItem>>(admin, "/api/agents");

        Assert.Equal(rows.Count(r => r.Status == AgentStatus.Active), summary.ActiveAgents);
        Assert.Equal(rows.Count(r => r.Status == AgentStatus.Suspended), summary.SuspendedAgents);
        Assert.Equal(rows.Sum(r => r.PendingReview), summary.PendingReview);
        Assert.Equal(rows.Sum(r => r.MissingReceipts), summary.MissingReceipts);
        Assert.Equal(rows.Count(r => r.MissingReceipts > 0), summary.AgentsWithMissingReceipts);
        Assert.Equal(
            rows.SelectMany(r => r.CommissionsDue).GroupBy(m => m.Currency).OrderBy(g => g.Key)
                .Select(g => new MoneyDto(g.Sum(m => m.Amount), g.Key)),
            summary.CommissionsDue);
    }

    // ── Profile ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Profile_has_the_header_numbers_and_tab_counts()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();

        var profile = await GetAsync<AgentProfile>(admin, $"/api/agents/{scenario.AgentId}");

        Assert.Equal(4, profile.StudentCount);
        Assert.Equal(1, profile.NewStudentsThisMonth); // Omar, enrolled 2 Nov
        Assert.Equal(2, profile.MissingReceipts);
        Assert.Equal(1, profile.PendingReview);
        Assert.Equal(3, profile.DueCommissionCount);
        Assert.Equal([Usd(850), Eur(300)], profile.CommissionsDue);
        Assert.Equal(5, profile.InstallmentCount);
        Assert.Equal(1, profile.DocumentCount);
        Assert.Equal(4, profile.CommissionCount);
        Assert.Empty(profile.Logins!);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/agents/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Agents_can_be_added_and_edited_with_validation()
    {
        var admin = await factory.AdminAsync();
        var body = new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = "سلمى ناصر",
            country = "لبنان",
            city = "بيروت",
            phone = "+961 3 000 000",
            email = "salma@example.com",
            contractStartsOn = "2026-01-01",
            contractEndsOn = "2027-12-31",
        };

        var created = await admin.PostAsJsonAsync("/api/agents", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var agent = (await created.Content.ReadFromJsonAsync<AgentProfile>(Json))!;
        Assert.Equal(new DateOnly(2027, 12, 31), agent.ContractEndsOn);

        var edited = await admin.PutAsJsonAsync($"/api/agents/{agent.Id}", body with { city = "طرابلس" });
        Assert.Equal("طرابلس", (await edited.Content.ReadFromJsonAsync<AgentProfile>(Json))!.City);

        var badDates = await admin.PostAsJsonAsync("/api/agents", body with { contractEndsOn = "2025-01-01" });
        var noName = await admin.PostAsJsonAsync("/api/agents", body with { fullName = "" });
        var badEmail = await admin.PostAsJsonAsync("/api/agents", body with { email = "nope" });
        Assert.Equal(HttpStatusCode.BadRequest, badDates.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badEmail.StatusCode);
    }

    [Fact]
    public async Task Suspending_an_agent_ends_their_open_session()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agentUser = await factory.NewUserAsync("Agent", scenario.AgentId);
        var admin = await factory.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await agentUser.GetAsync("/api/auth/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/agents/{scenario.AgentId}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agentUser.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(AgentStatus.Suspended,
            (await GetAsync<AgentProfile>(admin, $"/api/agents/{scenario.AgentId}")).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/agents/{scenario.AgentId}/activate", null)).StatusCode);
        Assert.Equal(AgentStatus.Active,
            (await GetAsync<AgentProfile>(admin, $"/api/agents/{scenario.AgentId}")).Status);
    }

    // ── Installments and receipt review ──────────────────────────────────────────

    [Fact]
    public async Task Installments_tab_lists_what_needs_attention_first()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();

        var rows = await GetAsync<List<AgentInstallmentRow>>(admin, $"/api/agents/{scenario.AgentId}/installments");

        Assert.Equal(
            [
                InstallmentStatus.PendingReview,
                InstallmentStatus.AwaitingReceipt,
                InstallmentStatus.Rejected,
                InstallmentStatus.Upcoming,
                InstallmentStatus.Confirmed,
            ],
            rows.Select(r => r.Status));
        Assert.Equal([0, 46, 15, 0, 0], rows.Select(r => r.DaysOverdue));
        Assert.Equal("عمر الشامي", rows[0].StudentName);
        Assert.Equal(Usd(2100), rows[0].Amount);
        Assert.Equal(scenario.PendingReceiptFileId, rows[0].LatestReceipt!.File!.Id);
        Assert.Null(rows[1].LatestReceipt);
        Assert.Equal("الصورة مو واضحة", rows[2].LatestReceipt!.RejectionReason);
    }

    [Fact]
    public async Task Confirming_a_receipt_records_the_reviewer_and_cannot_be_repeated()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();
        var adminId = (await GetAsync<Everest.Api.Auth.CurrentUser>(admin, "/api/auth/me")).Id;

        var confirm = await admin.PostAsync($"/api/receipts/{scenario.PendingReceiptId}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var row = (await confirm.Content.ReadFromJsonAsync<AgentInstallmentRow>(Json))!;
        Assert.Equal(InstallmentStatus.Confirmed, row.Status);
        Assert.Equal(FixedTimeProvider.Now, row.LatestReceipt!.ReviewedAt);

        var stored = await factory.WithDbAsync(db => db.PaymentReceipts.SingleAsync(r => r.Id == scenario.PendingReceiptId));
        Assert.Equal(adminId, stored.ReviewedById);

        var again = await admin.PostAsync($"/api/receipts/{scenario.PendingReceiptId}/confirm", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var reject = await admin.PostAsJsonAsync($"/api/receipts/{scenario.ConfirmedReceiptId}/reject", new { reason = "x" });
        Assert.Equal(HttpStatusCode.Conflict, reject.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/receipts/{Guid.NewGuid()}/confirm", null)).StatusCode);
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_marks_the_installment_rejected()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        // Receipts are reviewed by those who record payments: here the manager of the agent's market.
        var staff = await factory.NewMarketManagerAsync();

        var noReason = await staff.PostAsJsonAsync($"/api/receipts/{scenario.PendingReceiptId}/reject", new { reason = "   " });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        var rejected = await staff.PostAsJsonAsync($"/api/receipts/{scenario.PendingReceiptId}/reject", new { reason = "المبلغ ناقص" });
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var row = (await rejected.Content.ReadFromJsonAsync<AgentInstallmentRow>(Json))!;
        Assert.Equal(InstallmentStatus.Rejected, row.Status);
        Assert.Equal("المبلغ ناقص", row.LatestReceipt!.RejectionReason);
        Assert.Equal(11, row.DaysOverdue); // due 5 Nov; missing again now

        var profile = await GetAsync<AgentProfile>(staff, $"/api/agents/{scenario.AgentId}");
        Assert.Equal(0, profile.PendingReview);
        Assert.Equal(3, profile.MissingReceipts);
    }

    // ── Files ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Receipt_files_open_for_staff_and_the_owning_agent_only()
    {
        var mine = await AgentScenario.CreateAsync(factory);
        var other = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();
        var agentUser = await factory.NewUserAsync("Agent", mine.AgentId);

        var asStaff = await admin.GetAsync($"/api/files/{mine.PendingReceiptFileId}");
        Assert.Equal(HttpStatusCode.OK, asStaff.StatusCode);
        Assert.Equal("application/pdf", asStaff.Content.Headers.ContentType!.MediaType);
        Assert.Equal(AgentScenario.ReceiptBytes, await asStaff.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", asStaff.Headers.GetValues("X-Content-Type-Options").Single());

        var download = await admin.GetAsync($"/api/files/{mine.PendingReceiptFileId}?download=true");
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);

        Assert.Equal(HttpStatusCode.OK, (await agentUser.GetAsync($"/api/files/{mine.PendingReceiptFileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agentUser.GetAsync($"/api/files/{other.PendingReceiptFileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.NewClient().GetAsync($"/api/files/{mine.PendingReceiptFileId}")).StatusCode);
    }

    // ── Documents ────────────────────────────────────────────────────────────────

    private static MultipartFormDataContent Upload(string type, string title, byte[] bytes, string contentType, string fileName = "doc.pdf")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent
        {
            { new StringContent(type), "type" },
            { new StringContent(title), "title" },
            { file, "file", fileName },
        };
    }

    [Fact]
    public async Task Documents_tab_flags_missing_required_papers_and_accepts_uploads()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();

        var before = await GetAsync<AgentDocumentsResponse>(admin, $"/api/agents/{scenario.AgentId}/documents");
        Assert.Equal("عقد الوكالة", Assert.Single(before.Documents).Title);
        Assert.Equal([AgentDocumentType.IdentityDocument, AgentDocumentType.BankDetails], before.MissingRequired);

        var upload = await admin.PostAsync($"/api/agents/{scenario.AgentId}/documents",
            Upload("BankDetails", "معلومات الحساب البنكي", "%PDF bank"u8.ToArray(), "application/pdf", "iban.pdf"));
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var doc = (await upload.Content.ReadFromJsonAsync<AgentDocumentRow>(Json))!;
        Assert.Equal("iban.pdf", doc.File.FileName);

        var after = await GetAsync<AgentDocumentsResponse>(admin, $"/api/agents/{scenario.AgentId}/documents");
        Assert.Equal(2, after.Documents.Count);
        Assert.Equal([AgentDocumentType.IdentityDocument], after.MissingRequired);
        Assert.Equal("%PDF bank"u8.ToArray(), await (await admin.GetAsync($"/api/files/{doc.File.Id}")).Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Document_uploads_are_checked()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();
        var url = $"/api/agents/{scenario.AgentId}/documents";

        var html = await admin.PostAsync(url, Upload("Other", "x", "<script>"u8.ToArray(), "text/html", "x.html"));
        var tooBig = await admin.PostAsync(url, Upload("Other", "x", new byte[10 * 1024 * 1024 + 1], "application/pdf"));
        var noTitle = await admin.PostAsync(url, Upload("Other", " ", "%PDF"u8.ToArray(), "application/pdf"));

        Assert.Equal(HttpStatusCode.BadRequest, html.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noTitle.StatusCode);
        var docs = await GetAsync<AgentDocumentsResponse>(admin, url);
        Assert.Single(docs.Documents);
    }

    // ── Commissions and report ───────────────────────────────────────────────────

    [Fact]
    public async Task Accounting_asks_for_the_payout_and_the_ceo_approves_it()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var url = $"/api/agents/{scenario.AgentId}/commissions";

        var before = await GetAsync<StaffCommissions>(admin, url);
        Assert.Equal([CommissionStatus.Due, CommissionStatus.Due, CommissionStatus.Due, CommissionStatus.Paid],
            before.Rows.Select(c => c.Status));
        Assert.True(before.CanApprovePayout);

        // Accounting can't approve its own payout request: that's the CEO's.
        var asked = await PartnersTests.ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"{url}/request-payout", new { }));
        Assert.Equal(3, asked.Count);
        Assert.Equal([Usd(850), Eur(300)], asked.Total);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"{url}/approve-payout", new { })).StatusCode);
        Assert.False((await GetAsync<StaffCommissions>(finance, url)).CanApprovePayout);
        Assert.Equal(3, (await GetAsync<StaffCommissions>(admin, url)).Rows.Count(c => c.Status == CommissionStatus.PayoutRequested));

        var paid = await PartnersTests.ReadAsync<PayoutResult>(
            await admin.PostAsJsonAsync($"{url}/approve-payout", await TestMoney.PayoutAsync(factory, eur: 1000)));
        Assert.Equal(3, paid.Count);

        var after = (await GetAsync<StaffCommissions>(admin, url)).Rows;
        Assert.All(after, c => Assert.Equal(CommissionStatus.Paid, c.Status));
        Assert.Equal(3, after.Count(c => c.PaidOn == new DateOnly(2026, 11, 16)));
        Assert.Equal(new DateOnly(2026, 9, 1), Assert.Single(after, c => c.PaidOn != new DateOnly(2026, 11, 16)).PaidOn);

        var again = await PartnersTests.ReadAsync<PayoutResult>(await admin.PostAsJsonAsync($"{url}/approve-payout", new { }));
        Assert.Equal(0, again.Count);
    }

    [Fact]
    public async Task Commissions_cannot_be_paid_on_a_future_date()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();
        var url = $"/api/agents/{scenario.AgentId}/commissions";

        (await admin.PostAsJsonAsync($"{url}/request-payout", new { })).EnsureSuccessStatusCode();
        var pay = await admin.PostAsJsonAsync($"{url}/approve-payout", new { paidOn = "2026-11-17" });
        Assert.Equal(HttpStatusCode.BadRequest, pay.StatusCode);
        Assert.Equal(3, (await GetAsync<StaffCommissions>(admin, url)).Rows.Count(c => c.Status == CommissionStatus.PayoutRequested));
    }

    [Fact]
    public async Task Report_totals_and_monthly_rows()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();

        var report = await GetAsync<AgentReport>(admin, $"/api/agents/{scenario.AgentId}/report");

        Assert.Equal(1, report.ConfirmedInstallments);
        Assert.Equal(4, report.StudentCount);
        Assert.Equal([Usd(1250), Eur(300)], report.TotalCommissions);
        Assert.Equal([(2026, 11), (2026, 10), (2026, 9), (2026, 8)], report.Months.Select(m => (m.Year, m.Month)));

        var november = report.Months[0];
        Assert.Equal(1, november.NewStudents);        // Omar
        Assert.Equal(2, november.ReceiptsUploaded);   // Omar's (15 Nov) and Rahaf's rejected one (1 Nov)
        Assert.Equal([Usd(450)], november.Commissions);
        var october = report.Months[1];
        Assert.Equal(1, october.NewStudents);         // Rahaf
        Assert.Equal(0, october.ReceiptsUploaded);
        Assert.Equal([Eur(300)], october.Commissions);
    }
}
