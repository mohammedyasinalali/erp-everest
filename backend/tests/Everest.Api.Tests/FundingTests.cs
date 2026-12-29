using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Applications;
using Everest.Api.Auth;
using Everest.Api.Sales;
using Everest.Api.Students;
using Everest.Api.StudentServices;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>How an installment is covered: student, cashback, Everest's advance and the university's rest (owner spec R02-04).</summary>
[Collection(ApiCollection.Name)]
public class FundingTests(ApiFactory factory)
{
    /// <summary>A registered student whose offer's cashback of <paramref name="cashback"/> USD is approved, with a 1500 installment.</summary>
    private async Task<(Guid StudentId, Guid EnrollmentId, Guid InstallmentId)> RegisteredAsync(HttpClient ceo, decimal cashback)
    {
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(ceo, universityId);
        var appId = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", SalesTests.Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", SalesTests.Letter("FinalAcceptance")));
        var student = await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{application.Application.Student.Id}"));

        var lead = await SalesTests.LeadAsync(consultant, new { fullName = student.FullName, phone = "+90 7", source = "Social" });
        await ReadAsync<LeadDetail>(await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/convert",
            new { passportNumber = student.PassportNumber, passportCountry = student.PassportCountry }));
        var programId = (await ProgramsTests.CreateAsync(ceo, ProgramsTests.Body(universityId, name: "Pharmacy", annualFee: 10000))).Id;
        await ReadAsync<LeadDetail>(await consultant.PutAsJsonAsync($"/api/leads/{lead.Id}/offer",
            new { programId, price = 10000, cashback, applicationId = appId }));
        if (cashback > 0)
        {
            await ReadAsync<LeadDetail>(await ceo.PostAsJsonAsync($"/api/leads/{lead.Id}/offer/approve", new { }));
        }

        var enrollmentId = registered.EnrollmentId!.Value;
        var withPlan = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/enrollments/{enrollmentId}/installments",
            new { amount = 1500, currency = "USD", dueOn = "2026-12-01" }), HttpStatusCode.Created);
        return (student.Id, enrollmentId, withPlan.Installments.Single(i => i.Amount.Amount == 1500).Id);
    }

    [Fact]
    public async Task The_student_the_cashback_and_the_advance_are_kept_apart_and_the_advance_is_owed()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var (studentId, enrollmentId, installmentId) = await RegisteredAsync(ceo, 200);
        var url = $"/api/installments/{installmentId}/funding";

        // R02-04 acceptance: 500 from the student, 200 cashback and a 300 advance on a 1500 installment.
        var safe = await TestMoney.SafeAsync(factory, 1000);
        var split = await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url,
            new { studentShare = 500, cashback = 200, advance = 300, advanceDueOn = "2027-01-15", guarantors = "أبو أحمد", locationId = safe }));
        Assert.Equal((500m, 200m, 300m, 500m), (split.StudentShare, split.Cashback, split.Advance, split.UniversityRemaining));
        Assert.Equal(300m, split.AdvanceOwed);
        Assert.NotNull(split.AdvanceObligationId);

        // Only the approved cashback; the parts never pass the installment; an advance needs its due day.
        var tooMuchCashback = await finance.PutAsJsonAsync(url, new { studentShare = 500, cashback = 250, advance = 300, advanceDueOn = "2027-01-15" });
        Assert.Equal(HttpStatusCode.Conflict, tooMuchCashback.StatusCode);
        Assert.Contains("cashback_not_approved", await tooMuchCashback.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PutAsJsonAsync(url,
            new { studentShare = 1100, cashback = 200, advance = 300, advanceDueOn = "2027-01-15" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PutAsJsonAsync(url,
            new { studentShare = 500, cashback = 200, advance = 400, advanceDueOn = "2027-01-15" })).StatusCode);

        // The student's part changes freely; the university's rest follows.
        var more = await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url,
            new { studentShare = 700, cashback = 200, advance = 300, advanceDueOn = "2027-01-15", guarantors = "أبو أحمد" }));
        Assert.Equal(300m, more.UniversityRemaining);

        // The agreement is attached as a file.
        var pdf = new ByteArrayContent("%PDF-1.4 agreement"u8.ToArray());
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var attached = await ReadAsync<FundingRow>(await finance.PostAsync($"{url}/agreement", new MultipartFormDataContent { { pdf, "file", "agreement.pdf" } }));
        Assert.Equal("agreement.pdf", attached.Agreement!.FileName);

        // A split installment keeps its currency and covers its parts; it can't be removed under the split.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PutAsJsonAsync($"/api/installments/{installmentId}",
            new { amount = 1000, currency = "USD", dueOn = "2026-12-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ceo.DeleteAsync($"/api/installments/{installmentId}")).StatusCode);

        var view = await ReadAsync<StudentFundingView>(await ceo.GetAsync($"/api/students/{studentId}/funding"));
        Assert.Equal((200m, 200m), (view.Cashback.Single(c => c.EnrollmentId == enrollmentId).Approved, view.Cashback.Single().Used));

        // Removing the split cancels the advance the student owed while nothing was paid.
        Assert.Equal(HttpStatusCode.NoContent, (await finance.DeleteAsync(url)).StatusCode);
        Assert.Empty((await ReadAsync<StudentFundingView>(await ceo.GetAsync($"/api/students/{studentId}/funding"))).Rows);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.NewUserAsync("Staff", position: "SalesConsultant"))
            .PutAsJsonAsync(url, new { studentShare = 1, cashback = 0, advance = 0 })).StatusCode);
    }

    [Fact]
    public async Task A_late_advance_is_alerted_to_the_consultant_their_manager_and_the_deputy_once_a_day()
    {
        var ceo = await factory.AdminAsync();
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var consultantId = (await consultant.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.Id;
        var managerId = (await manager.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.Id;
        (await ceo.PostAsJsonAsync("/api/employees", new
        {
            fullName = "مستشار المبيعات", jobTitle = "Consultant", department = "Sales", phone = "1", hiredOn = "2025-01-01",
            annualLeaveDays = 14, userId = consultantId, managerId,
        })).EnsureSuccessStatusCode();

        var (_, _, installmentId) = await RegisteredAsync(ceo, 0);
        var split = await ReadAsync<FundingRow>(await ceo.PutAsJsonAsync($"/api/installments/{installmentId}/funding",
            new
            {
                studentShare = 0, cashback = 0, advance = 300, advanceDueOn = "2026-11-20", responsibleId = consultantId,
                locationId = await TestMoney.SafeAsync(factory, 1000),
            }));
        Assert.False(split.AdvanceLate);

        // The due day passes (the test clock is fixed, so the day is moved back instead).
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EverestDbContext>();
            await db.Database.ExecuteSqlAsync($"UPDATE installment_fundings SET advance_due_on = '2026-11-10' WHERE id = {split.Id}");
            var alerts = scope.ServiceProvider.GetRequiredService<AdvanceAlerts>();
            Assert.True(await alerts.RunAsync() >= 1);
            Assert.Equal(0, await alerts.RunAsync());
        }

        foreach (var who in new[] { consultant, manager, deputy })
        {
            using var notes = JsonDocument.Parse(await who.GetStringAsync("/api/notifications"));
            var late = notes.RootElement.GetProperty("items").EnumerateArray().Where(n => n.GetProperty("type").GetString() == "AdvanceLate").ToList();
            Assert.Contains(late, n => n.GetProperty("data").GetProperty("amount").GetString() == "300");
        }

        // The rest of the split can still be changed though the advance is late.
        var noted = await ReadAsync<FundingRow>(await ceo.PutAsJsonAsync($"/api/installments/{installmentId}/funding",
            new { studentShare = 100, cashback = 0, advance = 300, advanceDueOn = "2026-11-10", responsibleId = consultantId, note = "وعد يدفع" }));
        Assert.Equal((100m, true), (noted.StudentShare, noted.AdvanceLate));
    }
}
