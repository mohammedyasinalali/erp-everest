using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Applications;
using Everest.Api.Auth;
using Everest.Api.Employees;
using Everest.Api.Sales;
using Everest.Api.Students;
using Everest.Api.StudentServices;
using Everest.Api.Treasury;
using Everest.Domain.Notifications;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>How an installment is covered: student, cashback, Everest's advance and the university's rest (owner spec R02-04).</summary>
[Collection(ApiCollection.Name)]
public class FundingTests(ApiFactory factory)
{
    /// <summary>
    /// A registered student whose offer's cashback of <paramref name="cashback"/> USD is approved, with a 1500 installment.
    /// They came directly: the inquiry of <paramref name="consultant"/> (a new one when none is given) became the student.
    /// </summary>
    private async Task<(Guid StudentId, Guid EnrollmentId, Guid InstallmentId)> RegisteredAsync(
        HttpClient ceo, decimal cashback, HttpClient? consultant = null)
    {
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        consultant ??= await factory.NewUserAsync("Staff", position: "SalesConsultant");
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
    public async Task An_advance_says_who_took_the_money_when_it_was_not_the_student()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var (studentId, _, installmentId) = await RegisteredAsync(ceo, 0);
        var student = (await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{studentId}"))).FullName;
        var safe = await TestMoney.SafeAsync(factory, 1000);
        var url = $"/api/installments/{installmentId}/funding";
        object Split(string? actualRecipient, Guid? movementId = null) => new
        {
            studentShare = 500, cashback = 0, advance = 300, advanceDueOn = "2027-01-15", actualRecipient,
            locationId = movementId is null ? safe : (Guid?)null, movementId,
        };
        async Task<MovementRow> PaymentAsync(FundingRow split) =>
            (await ReadAsync<LocationView>(await finance.GetAsync($"/api/treasury/locations/{safe}"))).Movements.Single(m => m.Id == split.AdvanceMovementId);

        // R07-03: the advance is the student's. Whoever took the money in hand is written when that is someone else.
        var taken = await PaymentAsync(await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url, Split("  والد الطالب "))));
        Assert.Equal((CashMovementKind.Payment, student, "والد الطالب"), (taken.Kind, taken.Counterparty, taken.ActualRecipient));

        // A payment already in the treasury says there who took it: the split doesn't say it a second time.
        Assert.Equal(HttpStatusCode.NoContent, (await ceo.DeleteAsync(url)).StatusCode);
        var again = await finance.PutAsJsonAsync(url, Split("عم الطالب", taken.Id));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("\"actualRecipient\"", await again.Content.ReadAsStringAsync());
        var picked = await PaymentAsync(await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url, Split(null, taken.Id))));
        Assert.Equal((taken.Id, "والد الطالب"), (picked.Id, picked.ActualRecipient));

        // Nothing written: the student took it, as before.
        Assert.Equal(HttpStatusCode.NoContent, (await ceo.DeleteAsync(url)).StatusCode);
        var (_, _, otherInstallment) = await RegisteredAsync(ceo, 0);
        var own = await ReadAsync<FundingRow>(await finance.PutAsJsonAsync($"/api/installments/{otherInstallment}/funding", Split(null)));
        Assert.Null((await PaymentAsync(own)).ActualRecipient);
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
        Assert.Equal(HttpStatusCode.NoContent, (await ceo.DeleteAsync(url)).StatusCode);
        Assert.Empty((await ReadAsync<StudentFundingView>(await ceo.GetAsync($"/api/students/{studentId}/funding"))).Rows);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.NewUserAsync("Staff", position: "SalesConsultant"))
            .PutAsJsonAsync(url, new { studentShare = 1, cashback = 0, advance = 0 })).StatusCode);
    }

    [Fact]
    public async Task Removing_a_split_cancels_an_owed_advance_only_for_who_may_cancel_it_in_the_treasury()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var (studentId, _, installmentId) = await RegisteredAsync(ceo, 0);
        var url = $"/api/installments/{installmentId}/funding";
        async Task<FundingRow?> SplitAsync() =>
            (await ReadAsync<StudentFundingView>(await ceo.GetAsync($"/api/students/{studentId}/funding"))).Rows.SingleOrDefault();
        async Task<List<MovementRow>> FreePaymentsAsync() =>
            (await ReadAsync<TreasuryOverview>(await finance.GetAsync("/api/treasury"))).FreePayments ?? [];

        async Task<bool> MayRemoveAsync(HttpClient who) =>
            (await ReadAsync<StudentFundingView>(await who.GetAsync($"/api/students/{studentId}/funding"))).Rows.Single().CanRemove;

        // A split with no advance cancels nothing: it stays with whoever splits installments.
        Assert.True((await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url, new { studentShare = 500, cashback = 0, advance = 0 }))).CanRemove);
        Assert.Equal(HttpStatusCode.NoContent, (await finance.DeleteAsync(url)).StatusCode);

        // With an advance the student owes, removing the split cancels that debt. The treasury asks the deputy or the
        // CEO for the same act (R07-04), so it isn't finance's here either.
        var split = await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url, new
        {
            studentShare = 500, cashback = 0, advance = 300, advanceDueOn = "2027-01-15", locationId = await TestMoney.SafeAsync(factory, 1000),
        }));
        var payment = split.AdvanceMovementId!.Value;
        Assert.Equal(HttpStatusCode.Forbidden,
            (await finance.PostAsJsonAsync($"/api/treasury/obligations/{split.AdvanceObligationId}/cancel", new { reason = "Entered twice" })).StatusCode);
        var refused = await finance.DeleteAsync(url);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("advance_cancel_not_allowed", await CodeAsync(refused));
        Assert.Equal(300m, (await SplitAsync())!.AdvanceOwed);
        // The screen is told who may, so it offers the removal to nobody else.
        Assert.Equal((false, true, true), (await MayRemoveAsync(finance), await MayRemoveAsync(deputy), await MayRemoveAsync(ceo)));
        // While the advance stands, its payment says what it's for.
        Assert.DoesNotContain(await FreePaymentsAsync(), m => m.Id == payment);

        // The deputy removes it, and the advance goes with it.
        Assert.Equal(HttpStatusCode.NoContent, (await deputy.DeleteAsync(url)).StatusCode);
        Assert.Null(await SplitAsync());
        var advance = (await ReadAsync<ObligationView>(await ceo.GetAsync($"/api/treasury/obligations/{split.AdvanceObligationId}"))).Obligation;
        Assert.Equal(ObligationStatus.Cancelled, advance.Status);

        // The money did go out. Its payment no longer says what it's for, and whoever sees the treasury sees it waiting.
        var left = Assert.Single(await FreePaymentsAsync(), m => m.Id == payment);
        Assert.Equal((CashMovementKind.Payment, 300m, (decimal?)300m), (left.Kind, left.Amount, left.Free));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await (await factory.NewUserAsync("Staff", position: "Marketing")).GetAsync("/api/treasury")).StatusCode);

        // An advance cancelled in the treasury itself leaves its split nothing to cancel: finance removes that one.
        // The payment it went out with is picked again, so it says what it's for once more.
        split = await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url,
            new { studentShare = 500, cashback = 0, advance = 300, advanceDueOn = "2027-01-15", movementId = payment }));
        Assert.DoesNotContain(await FreePaymentsAsync(), m => m.Id == payment);
        await ReadAsync<ObligationRow>(await deputy.PostAsJsonAsync($"/api/treasury/obligations/{split.AdvanceObligationId}/cancel",
            new { reason = "The student left" }));
        Assert.Contains(await FreePaymentsAsync(), m => m.Id == payment);
        Assert.True(await MayRemoveAsync(finance));
        Assert.Equal(HttpStatusCode.NoContent, (await finance.DeleteAsync(url)).StatusCode);

        // Reversed because the money came back, it's gone from the list.
        await ReadAsync<MovementRow>(await deputy.PostAsJsonAsync($"/api/treasury/movements/{payment}/reverse", new { reason = "Money returned" }));
        Assert.DoesNotContain(await FreePaymentsAsync(), m => m.Id == payment);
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

    [Fact]
    public async Task A_late_advance_reaches_who_answers_for_the_student_when_nobody_was_named_on_the_split()
    {
        var ceo = await factory.AdminAsync();
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        async Task<Guid> IdAsync(HttpClient who) => (await who.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.Id;
        var (consultantId, managerId, deputyId) = (await IdAsync(consultant), await IdAsync(manager), await IdAsync(deputy));
        var employee = await ReadAsync<EmployeeProfile>(await ceo.PostAsJsonAsync("/api/employees", new
        {
            fullName = "مستشار الطالب", jobTitle = "Consultant", department = "Sales", phone = "1", hiredOn = "2025-01-01",
            annualLeaveDays = 14, userId = consultantId, managerId,
        }), HttpStatusCode.Created);

        // A student who came directly: the consultant whose inquiry became the student answers for them. On the split
        // "responsible" is left as the form shows it, so nobody is named.
        var (studentId, _, installmentId) = await RegisteredAsync(ceo, 0, consultant);
        var split = await ReadAsync<FundingRow>(await ceo.PutAsJsonAsync($"/api/installments/{installmentId}/funding", new
        {
            studentShare = 0, cashback = 0, advance = 300, advanceDueOn = "2026-11-20", locationId = await TestMoney.SafeAsync(factory, 1000),
        }));
        Assert.Equal(consultantId, split.Responsible?.Id);

        var link = $"/students/{studentId}";
        async Task<(int Consultant, int Manager, int Deputy)> ToldAsync()
        {
            var told = await factory.WithDbAsync(db => db.Notifications
                .Where(n => n.Type == NotificationType.AdvanceLate && n.Link == link).Select(n => n.UserId).ToListAsync());
            return (told.Count(u => u == consultantId), told.Count(u => u == managerId), told.Count(u => u == deputyId));
        }

        // The due day passes, or another day comes (the test clock is fixed, so the split is moved back instead).
        async Task LateAsync(bool named)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<EverestDbContext>();
            await db.Database.ExecuteSqlAsync($"UPDATE installment_fundings SET advance_due_on = '2026-11-10', alerted_on = NULL WHERE id = {split.Id}");
            if (!named)
            {
                await db.Database.ExecuteSqlAsync($"UPDATE installment_fundings SET responsible_id = NULL WHERE id = {split.Id}");
            }

            Assert.True(await scope.ServiceProvider.GetRequiredService<AdvanceAlerts>().RunAsync() >= 1);
        }

        // R02-04: the consultant, their manager and the deputy, not the deputy alone.
        await LateAsync(named: true);
        Assert.Equal((1, 1, 1), await ToldAsync());

        // A split saved earlier with nobody on it is alerted the same way.
        await LateAsync(named: false);
        Assert.Equal((2, 2, 2), await ToldAsync());

        // Once the consultant's leaving is decided they answer for nothing any more (R09-04), also during the handover:
        // their manager and the deputy still hear of it.
        var departure = await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"/api/employees/{employee.Id}/departure",
            new { lastDay = "2026-11-30", reason = "استقالة" }), HttpStatusCode.Created);
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"/api/departures/{departure.Id}/decide",
            new { decision = "Handover", handoverUntil = FixedTimeProvider.Now.AddDays(3), permissions = new[] { "leads.manage" } }));
        await LateAsync(named: true);
        Assert.Equal((2, 3, 3), await ToldAsync());
    }

    [Fact]
    public async Task An_agent_s_student_s_advance_is_answered_for_by_the_account_s_owner_before_any_payment()
    {
        var ceo = await factory.AdminAsync();
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var ownerId = (await owner.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.Id;
        var agent = await ReadAsync<Everest.Api.Agents.AgentProfile>(await owner.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId, fullName = $"وكيل {Guid.NewGuid():N}"[..14], country = "Turkey", city = "Istanbul",
            phone = "+90 1",
        }), HttpStatusCode.Created);
        var application = await ApplicationAsync(ceo, await ProgramsTests.UniversityAsync(ceo), agentId: agent.Id);
        var stage = $"/api/applications/{application.Application.Id}/stage";
        await ReadAsync<ApplicationDetail>(await ceo.PostAsync(stage, SalesTests.Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await ceo.PostAsync(stage, SalesTests.Letter("FinalAcceptance")));
        var plan = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/enrollments/{registered.EnrollmentId}/installments",
            new { amount = 1500, currency = "USD", dueOn = "2026-12-01" }), HttpStatusCode.Created);

        // No payment was confirmed yet, so the registration counts in nobody's book: the owner of the agent's account
        // answers for the advance, and hears of it when it's late.
        var split = await ReadAsync<FundingRow>(await ceo.PutAsJsonAsync($"/api/installments/{plan.Installments.Single().Id}/funding", new
        {
            studentShare = 0, cashback = 0, advance = 300, advanceDueOn = "2026-11-20", locationId = await TestMoney.SafeAsync(factory, 1000),
        }));
        Assert.Equal(ownerId, split.Responsible?.Id);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EverestDbContext>();
        await db.Database.ExecuteSqlAsync($"UPDATE installment_fundings SET advance_due_on = '2026-11-10', responsible_id = NULL WHERE id = {split.Id}");
        Assert.True(await scope.ServiceProvider.GetRequiredService<AdvanceAlerts>().RunAsync() >= 1);
        var link = $"/students/{application.Application.Student.Id}";
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.Type == NotificationType.AdvanceLate && n.Link == link && n.UserId == ownerId));
    }
}
