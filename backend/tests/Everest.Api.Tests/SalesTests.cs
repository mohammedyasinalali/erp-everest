using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Sales;
using Everest.Api.Students;
using Everest.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Inquiries, follow-ups, conversion to a student and price offers (owner spec R02-01, R02-02).</summary>
[Collection(ApiCollection.Name)]
public class SalesTests(ApiFactory factory)
{
    private Task<HttpClient> ConsultantAsync() => factory.NewUserAsync("Staff", position: "SalesConsultant");

    private Task<HttpClient> ManagerAsync() => factory.NewUserAsync("Staff", position: "SalesManager");

    private static string Passport() => "P" + Random.Shared.NextInt64(10_000_000, 99_999_999);

    internal static async Task<LeadDetail> LeadAsync(HttpClient client, object body) =>
        await ReadAsync<LeadDetail>(await client.PostAsJsonAsync("/api/leads", body), HttpStatusCode.Created);

    [Fact]
    public async Task A_referral_becomes_one_student_and_keeps_the_referral()
    {
        var consultant = await ConsultantAsync();
        var colleague = await ConsultantAsync();
        var manager = await ManagerAsync();

        var lead = await LeadAsync(consultant, new
        {
            fullName = "سارة الحلبي",
            phone = "+90 555 111 22 33",
            source = "Referral",
            interest = "طب بشري",
            followUpOn = "2026-11-20",
            referrerName = "أبو سامر",
        });
        Assert.Equal((LeadStatus.New, "أبو سامر", true), (lead.Status, lead.ReferrerName, lead.IsAttributed));

        // A consultant works on their own inquiries; the sales manager sees everyone's.
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.GetAsync($"/api/leads/{lead.Id}")).StatusCode);
        var mine = (await colleague.GetFromJsonAsync<LeadsPage>("/api/leads", Json))!;
        Assert.DoesNotContain(mine.Items, l => l.Id == lead.Id);
        Assert.Contains((await manager.GetFromJsonAsync<LeadsPage>("/api/leads?search=سارة", Json))!.Items, l => l.Id == lead.Id);

        // A consultant can't hand it to someone else.
        var handOff = await consultant.PutAsJsonAsync($"/api/leads/{lead.Id}", new
        {
            fullName = "سارة الحلبي", phone = "+90 555 111 22 33", source = "Referral", consultantId = Guid.NewGuid(),
        });
        Assert.Equal(HttpStatusCode.BadRequest, handOff.StatusCode);

        var called = await ReadAsync<LeadDetail>(await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/notes",
            new { text = "حكينا، بدها تشوف الأسعار", nextFollowUpOn = "2026-11-25" }));
        Assert.Equal((LeadStatus.Contacted, new DateOnly(2026, 11, 25)), (called.Status, called.FollowUpOn));
        Assert.Single(called.Notes);

        // Converting by passport: the name and phone carry over; the referral and its date stay on the inquiry.
        var passport = Passport();
        var converted = await ReadAsync<LeadDetail>(await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/convert",
            new { passportNumber = passport, passportCountry = "SY", nationality = "سوريا" }));
        Assert.Equal(LeadStatus.Converted, converted.Status);
        Assert.Equal(("سارة الحلبي", "أبو سامر"), (converted.Student!.Name, converted.ReferrerName));
        Assert.NotNull(converted.ConvertedAt);
        var student = await ReadAsync<StudentProfile>(await consultant.GetAsync($"/api/students/{converted.Student.Id}"));
        Assert.Equal(("+90 555 111 22 33", passport), (student.Phone, student.PassportNumber));

        // The same passport through another inquiry links the same student: one student, not two.
        var again = await LeadAsync(manager, new { fullName = "Sara Halabi", phone = "+90 555 111 22 33", source = "WalkIn" });
        var linked = await ReadAsync<LeadDetail>(await manager.PostAsJsonAsync($"/api/leads/{again.Id}/convert",
            new { passportNumber = passport.ToLowerInvariant(), passportCountry = "sy" }));
        Assert.Equal(converted.Student.Id, linked.Student!.Id);

        // A closed inquiry takes no more notes.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/notes", new { text = "x" })).StatusCode);
    }

    [Fact]
    public async Task A_broadcast_without_its_id_is_not_attributed_and_a_lost_inquiry_keeps_its_reason()
    {
        var consultant = await ConsultantAsync();
        var lead = await LeadAsync(consultant, new { fullName = "زائر", phone = "+963 900 000 000", source = "Broadcast" });
        Assert.False(lead.IsAttributed);
        var tagged = await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync($"/api/leads/{lead.Id}",
            new { fullName = "زائر", phone = "+963 900 000 000", source = "Broadcast", broadcastRef = "LIVE-2026-11-14" }));
        Assert.True(tagged.IsAttributed);

        Assert.Equal(HttpStatusCode.BadRequest, (await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/lost", new { reason = "" })).StatusCode);
        var lost = await ReadAsync<LeadDetail>(await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/lost", new { reason = "السعر عالي" }));
        Assert.Equal((LeadStatus.Lost, "السعر عالي"), (lost.Status, lost.LostReason));
        var reopened = await ReadAsync<LeadDetail>(await consultant.PostAsync($"/api/leads/{lead.Id}/reopen", null));
        Assert.Equal(LeadStatus.Contacted, reopened.Status);
    }

    [Fact]
    public async Task The_manager_is_told_of_a_waiting_offer_and_an_offer_past_its_date_is_made_again()
    {
        var ceo = await factory.AdminAsync();
        var consultant = await ConsultantAsync();
        var manager = await ManagerAsync();
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var program = await ProgramsTests.CreateAsync(ceo, ProgramsTests.Body(universityId, annualFee: 10000));
        await ReadAsync<ProgramPrice>(await manager.PutAsJsonAsync($"/api/leads/program-price/{program.Id}", new { minimumPrice = 9000 }));
        var lead = await LeadAsync(consultant, new { fullName = "هادي", phone = "+90 7", source = "Website" });
        var url = $"/api/leads/{lead.Id}/offer";
        async Task<List<System.Text.Json.JsonElement>> NoticesAsync(HttpClient user, string type)
        {
            var notes = System.Text.Json.JsonDocument.Parse(await user.GetStringAsync("/api/notifications"));
            return notes.RootElement.GetProperty("items").EnumerateArray()
                .Where(n => n.GetProperty("type").GetString() == type && n.GetProperty("link").GetString() == $"/sales/{lead.Id}").ToList();
        }

        // An offer already past its date isn't an offer.
        var past = await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 9500, validUntil = "2026-11-10" });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        Assert.Contains("validUntil", await past.Content.ReadAsStringAsync());

        // Inside the limits nobody needs to decide, so nobody is told.
        await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 9500, validUntil = "2026-11-20" }));
        Assert.Empty(await NoticesAsync(manager, "OfferApprovalNeeded"));

        // R02-02: below the minimum it waits, and whoever approves offers hears of it. Marketing doesn't.
        await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 8500, validUntil = "2026-11-20" }));
        Assert.Single(await NoticesAsync(manager, "OfferApprovalNeeded"));
        Assert.Single(await NoticesAsync(ceo, "OfferApprovalNeeded"));
        Assert.Empty(await NoticesAsync(marketing, "OfferApprovalNeeded"));
        Assert.Empty(await NoticesAsync(consultant, "OfferApprovalNeeded"));

        // Its date passes while it waits: it can't be approved as it is, and it comes back to the follow-ups.
        await factory.WithDbAsync(async db =>
            await db.Offers.Where(o => o.LeadId == lead.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.ValidUntil, new DateOnly(2026, 11, 15))));
        var expired = await manager.PostAsJsonAsync($"{url}/approve", new { });
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.Contains("validity", await expired.Content.ReadAsStringAsync());
        Assert.Contains("\"expired\":true", await consultant.GetStringAsync($"/api/leads/{lead.Id}"));
        Assert.Contains((await consultant.GetFromJsonAsync<LeadsPage>("/api/leads?view=followups", Json))!.Items, l => l.Id == lead.Id);

        // Made again with a new date, it is decided, and the consultant is told how.
        await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 8500, validUntil = "2026-11-30" }));
        Assert.Contains("\"expired\":false", await consultant.GetStringAsync($"/api/leads/{lead.Id}"));
        await ReadAsync<LeadDetail>(await manager.PostAsJsonAsync($"{url}/approve", new { note = "موافق" }));
        var decided = Assert.Single(await NoticesAsync(consultant, "OfferDecided"));
        Assert.Equal("Approved", decided.GetProperty("data").GetProperty("status").GetString());
    }

    [Fact]
    public async Task An_offer_below_the_minimum_waits_for_the_manager_and_the_first_price_is_kept()
    {
        var ceo = await factory.AdminAsync();
        var consultant = await ConsultantAsync();
        var manager = await ManagerAsync();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var program = await ProgramsTests.CreateAsync(ceo, ProgramsTests.Body(universityId, annualFee: 10000));

        // The sales manager sets the minimum; a consultant can't.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await consultant.PutAsJsonAsync($"/api/leads/program-price/{program.Id}", new { minimumPrice = 8000 })).StatusCode);
        var price = await ReadAsync<ProgramPrice>(await manager.PutAsJsonAsync($"/api/leads/program-price/{program.Id}", new { minimumPrice = 9000 }));
        Assert.Equal((10000m, 9000m), (price.BasePrice, price.MinimumPrice));

        var lead = await LeadAsync(consultant, new { fullName = "عمر", phone = "+90 1", source = "Website" });
        var url = $"/api/leads/{lead.Id}/offer";
        var within = await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 9500 }));
        Assert.Equal((OfferStatus.Approved, 9500m, 500m), (within.Offer!.Status, within.Offer.FirstPrice, within.Offer.Discount));
        Assert.Equal(LeadStatus.Negotiating, within.Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 10500 })).StatusCode);

        // R02-02: below the minimum stays pending until approved; the first offer isn't erased by negotiating.
        var below = await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 8500 }));
        Assert.Equal((OfferStatus.PendingApproval, 9500m, 8500m), (below.Offer!.Status, below.Offer.FirstPrice, below.Offer.FinalPrice));
        Assert.False(below.CanApproveOffer);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PostAsJsonAsync($"{url}/approve", new { })).StatusCode);

        var queue = (await manager.GetFromJsonAsync<LeadsPage>("/api/leads?view=offers", Json))!;
        Assert.Contains(queue.Items, l => l.Id == lead.Id);
        Assert.True((await ReadAsync<LeadDetail>(await manager.GetAsync($"/api/leads/{lead.Id}"))).CanApproveOffer);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"{url}/reject", new { })).StatusCode);
        var approved = await ReadAsync<LeadDetail>(await manager.PostAsJsonAsync($"{url}/approve", new { note = "طالب متفوق" }));
        Assert.Equal((OfferStatus.Approved, "طالب متفوق"), (approved.Offer!.Status, approved.Offer.DecisionNote));

        // Cashback and exceptions wait too, and a new round needs approving again.
        var cashback = await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync(url, new { programId = program.Id, price = 9500, cashback = 200 }));
        Assert.Equal(OfferStatus.PendingApproval, cashback.Offer!.Status);
        var rejected = await ReadAsync<LeadDetail>(await manager.PostAsJsonAsync($"{url}/reject", new { note = "بلا كاش باك" }));
        Assert.Equal(OfferStatus.Rejected, rejected.Offer!.Status);

        // The manager's own offer is approved by someone else.
        var own = await LeadAsync(manager, new { fullName = "ليلى", phone = "+90 2", source = "Website" });
        await ReadAsync<LeadDetail>(await manager.PutAsJsonAsync($"/api/leads/{own.Id}/offer",
            new { programId = program.Id, price = 9500, exception = "قسط على دفعتين" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"/api/leads/{own.Id}/offer/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ceo.PostAsJsonAsync($"/api/leads/{own.Id}/offer/approve", new { })).StatusCode);
    }

    [Fact]
    public async Task Approved_cashback_and_the_agent_share_never_stack_above_everest()
    {
        var ceo = await factory.AdminAsync();
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var consultant = await ConsultantAsync();
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var agent = await ReadAsync<AgentProfile>(await owner.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..12], country = "Turkey", city = "Istanbul", phone = "+90 500 000 00 00",
        }), HttpStatusCode.Created);

        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(ceo, universityId, agentId: agent.Id);
        var appId = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("FinalAcceptance")));
        var student = await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{application.Application.Student.Id}"));

        // The inquiry that brought them links the same student, and its 300 cashback is approved on this application.
        var lead = await LeadAsync(consultant, new { fullName = student.FullName, phone = "+90 3", source = "Social" });
        await ReadAsync<LeadDetail>(await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/convert",
            new { passportNumber = student.PassportNumber, passportCountry = student.PassportCountry }));
        var programId = (await ProgramsTests.CreateAsync(ceo, ProgramsTests.Body(universityId, name: "Dentistry", annualFee: 10000))).Id;
        await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync($"/api/leads/{lead.Id}/offer",
            new { programId, price = 10000, cashback = 300, applicationId = appId }));
        await ReadAsync<LeadDetail>(await ceo.PostAsJsonAsync($"/api/leads/{lead.Id}/offer/approve", new { }));

        // Everest gets 1500; with 300 cashback the agent's share fits in 1200 (R05-02).
        var share = $"/api/enrollments/{registered.EnrollmentId}/commission";
        var over = await owner.PutAsJsonAsync(share, new { amount = new { amount = 1300m, currency = "USD" } });
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("cashback", await over.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK,
            (await owner.PutAsJsonAsync(share, new { amount = new { amount = 1200m, currency = "USD" } })).StatusCode);
    }

    internal static MultipartFormDataContent Letter(string stage)
    {
        var file = new ByteArrayContent("%PDF-1.4 letter"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { new StringContent(stage), "stage" }, { file, "file", "letter.pdf" } };
    }
}
