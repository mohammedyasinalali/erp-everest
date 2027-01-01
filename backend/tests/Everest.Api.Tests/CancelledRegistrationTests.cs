using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Commissions;
using Everest.Api.Portal;
using Everest.Api.Reports;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Domain.Students;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>
/// Cancelling a registered application keeps its registration and takes it out of everything that counts
/// (owner spec R01-04: a documented cancellation, nothing deleted).
/// </summary>
[Collection(ApiCollection.Name)]
public class CancelledRegistrationTests(ApiFactory factory)
{
    private static MultipartFormDataContent Letter(string stage) => Paper(("stage", stage));

    private static MultipartFormDataContent Receipt(decimal amount) =>
        Paper(("paidOn", "2026-11-14"), ("amount", amount.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("currency", "USD"));

    private static MultipartFormDataContent Paper(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        var file = new ByteArrayContent("%PDF-1.4 paper"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "paper.pdf");
        return form;
    }

    private static object Share(decimal amount) => new { amount = new { amount, currency = "USD" } };

    private sealed record Registered(
        HttpClient Ceo, HttpClient Deputy, HttpClient Finance, HttpClient Admissions, HttpClient Owner, HttpClient Agent,
        AgentProfile AgentProfile, Guid ApplicationId, StudentProfile Student, EnrollmentView Enrollment, string EverestUrl)
    {
        public string ApplicationUrl => $"/api/applications/{ApplicationId}";

        public string EnrollmentUrl => $"/api/enrollments/{Enrollment.Id}";

        public string AgentUrl => $"/api/agents/{AgentProfile.Id}";

        public string StudentUrl => $"/api/students/{Student.Id}";

        public Task<HttpResponseMessage> CancelAsync(HttpClient by) =>
            by.PostAsJsonAsync($"{ApplicationUrl}/cancel", new { reason = "الطالب انسحب", notes = "بلّغ الجامعة وما رح يداوم" });
    }

    /// <summary>
    /// An agent's student registered through an application and holding the student certificate: Everest's commission
    /// is confirmed (1500), and the agent's share (500) is approved and owed. One installment per day in
    /// <paramref name="dueOn"/>.
    /// </summary>
    private async Task<Registered> RegisteredAsync(params string[] dueOn)
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var agent = await ReadAsync<AgentProfile>(await owner.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..12],
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
        }), HttpStatusCode.Created);

        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(ceo, universityId, agentId: agent.Id);
        var url = $"/api/applications/{application.Application.Id}";
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"{url}/route", new { agreementId = partner.Versions[0].Id }));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"{url}/stage", Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"{url}/stage", Letter("FinalAcceptance")));
        var enrollmentUrl = $"/api/enrollments/{registered.EnrollmentId}";
        foreach (var day in dueOn)
        {
            await ReadAsync<EnrollmentView>(
                await finance.PostAsJsonAsync($"{enrollmentUrl}/installments", new { amount = 2000, currency = "USD", dueOn = day }),
                HttpStatusCode.Created);
        }

        var everest = (await finance.GetFromJsonAsync<CommissionsPage>(
            $"/api/commissions?all=true&search={application.Application.Code}", Json))!.Items.Single();
        var everestUrl = $"/api/commissions/{everest.Id}";
        await TestMoney.ProveAsync(finance, everestUrl, "PaymentProof", "EnrollmentConfirmed");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{everestUrl}/confirm", new { }));

        await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync($"{enrollmentUrl}/commission", Share(500)));
        await ReadAsync<EnrollmentView>(await finance.PostAsync($"{enrollmentUrl}/commission/approve", null));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"{url}/stage", Letter("Completed")));

        var student = await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{application.Application.Student.Id}"));
        var enrollment = Assert.Single(student.Enrollments);
        Assert.Equal(CommissionStatus.Due, enrollment.Commission!.Status);
        return new Registered(
            ceo, deputy, finance, admissions, owner, await factory.NewUserAsync("Agent", agent.Id), agent, application.Application.Id, student,
            enrollment, everestUrl);
    }

    private static async Task<StudentListItem> ListedAsync(Registered r) =>
        Assert.Single(await ReadAsync<List<StudentListItem>>(await r.Ceo.GetAsync($"/api/students?search={r.Student.Code}")));

    private static async Task<AgentListItem> AgentListedAsync(Registered r) =>
        (await ReadAsync<List<AgentListItem>>(await r.Ceo.GetAsync($"/api/agents?search={Uri.EscapeDataString(r.AgentProfile.FullName)}")))
        .Single(a => a.Id == r.AgentProfile.Id);

    /// <summary>Today's registrations and the shares owed to agents, as the management dashboard counts them.</summary>
    private static async Task<(int Registrations, int Owed)> CountedAsync(Registered r)
    {
        var summary = await ReadAsync<ManagementSummary>(await r.Ceo.GetAsync("/api/reports/management?period=day"));
        return (summary.Counts.Registrations, summary.Commitments.Sum(c => c.Count));
    }

    [Fact]
    public async Task Cancelling_a_registered_application_keeps_its_registration_and_takes_it_out_of_what_counts()
    {
        // One installment is already late, the other is next month's.
        var r = await RegisteredAsync("2026-11-10", "2026-12-10");
        var late = r.Enrollment.Installments[0];

        var counted = await CountedAsync(r);
        var listed = await ListedAsync(r);
        Assert.Equal((1, 2, 1, new DateOnly(2026, 11, 10)), (listed.Universities.Count, listed.Installments, listed.MissingReceipts, listed.NextDueOn));
        var agent = await ReadAsync<AgentProfile>(await r.Ceo.GetAsync(r.AgentUrl));
        Assert.Equal((1, 1, 2, 1), (agent.NewStudentsThisMonth, agent.MissingReceipts, agent.InstallmentCount, agent.DueCommissionCount));
        Assert.Equal(500m, Assert.Single((await AgentListedAsync(r)).CommissionsDue).Amount);

        // R01-04: after registration cancelling is the deputy's (or the CEO's), not admissions'.
        var notTheirs = await r.CancelAsync(r.Admissions);
        Assert.Equal(HttpStatusCode.Forbidden, notTheirs.StatusCode);
        Assert.Equal("deputy_only", await CodeAsync(notTheirs));
        var cancelled = await ReadAsync<ApplicationDetail>(await r.CancelAsync(r.Deputy));
        Assert.Equal(ApplicationStage.Cancelled, cancelled.Application.Stage);

        // It counts nowhere: not as a registration, not as installments waiting for a receipt, not as money owed.
        Assert.Equal((counted.Registrations - 1, counted.Owed - 1), await CountedAsync(r));
        listed = await ListedAsync(r);
        Assert.Equal((0, 0, 0, null), (listed.Universities.Count, listed.Installments, listed.MissingReceipts, listed.NextDueOn));
        agent = await ReadAsync<AgentProfile>(await r.Ceo.GetAsync(r.AgentUrl));
        Assert.Equal((0, 0, 0, 0), (agent.NewStudentsThisMonth, agent.MissingReceipts, agent.InstallmentCount, agent.DueCommissionCount));
        Assert.Empty(agent.CommissionsDue);
        var inList = await AgentListedAsync(r);
        Assert.Equal(0, inList.MissingReceipts);
        Assert.Empty(inList.CommissionsDue);
        var report = await ReadAsync<AgentReport>(await r.Ceo.GetAsync($"{r.AgentUrl}/report"));
        Assert.DoesNotContain(report.Months, m => m.NewStudents > 0 || m.Commissions.Count > 0);
        Assert.Empty(report.TotalCommissions);
        Assert.Empty(await ReadAsync<List<AgentInstallmentRow>>(await r.Ceo.GetAsync($"{r.AgentUrl}/installments")));

        // The agent is asked for no receipt on it, and is shown nothing owed on it.
        Assert.Empty(await ReadAsync<List<AgentInstallmentRow>>(await r.Agent.GetAsync("/api/portal/installments")));
        var portal = await ReadAsync<PortalSummary>(await r.Agent.GetAsync("/api/portal/summary"));
        Assert.Equal((0, 0, 0), (portal.MissingReceipts, portal.DueCommissionCount, portal.NewStudentsThisMonth));
        var theirs = await ReadAsync<PortalCommissions>(await r.Agent.GetAsync("/api/portal/commissions"));
        Assert.Equal(0, theirs.DueCount);
        Assert.Empty(theirs.Due);
        Assert.True(Assert.Single(theirs.Rows).RegistrationCancelled);

        // Nothing was deleted: the student's page shows it as cancelled, with who, when and why, and as it was.
        var profile = await ReadAsync<StudentProfile>(await r.Deputy.GetAsync(r.StudentUrl));
        var kept = Assert.Single(profile.Enrollments);
        Assert.NotNull(kept.Cancelled);
        Assert.Equal("الطالب انسحب", kept.Cancelled.Reason);
        Assert.False(string.IsNullOrWhiteSpace(kept.Cancelled.By));
        Assert.Equal((2, false, false), (kept.Installments.Count, kept.CanDelete, kept.CanSetCommission));
        Assert.All(kept.Installments, i => Assert.Equal((false, false, 0), (i.CanEdit, i.CanDelete, i.DaysOverdue)));
        Assert.Equal(500m, kept.Commission!.Amount.Amount);

        // Nothing on it changes from here on, by whoever could before.
        var payment = Paper(("paidOn", "2026-11-14"), ("amount", "2000"), ("currency", "USD"));
        foreach (var refused in new[]
                 {
                     await r.Finance.PostAsync($"/api/installments/{late.Id}/payment", payment),
                     await r.Finance.PutAsJsonAsync($"/api/installments/{late.Id}", new { amount = 2500, currency = "USD", dueOn = "2026-12-01" }),
                     await r.Finance.DeleteAsync($"/api/installments/{late.Id}"),
                     await r.Finance.PostAsJsonAsync($"{r.EnrollmentUrl}/installments", new { amount = 900, currency = "USD", dueOn = "2027-01-10" }),
                     await r.Deputy.PutAsJsonAsync(r.EnrollmentUrl, new { universityId = kept.University.Id, enrolledOn = "2026-11-01", program = kept.Program }),
                     await r.Deputy.DeleteAsync(r.EnrollmentUrl),
                     await r.Owner.PutAsJsonAsync($"{r.EnrollmentUrl}/commission", Share(400)),
                 })
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("registration_cancelled", await CodeAsync(refused));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await r.Agent.PostAsync($"/api/portal/installments/{late.Id}/receipt", Receipt(2000))).StatusCode);

        // The agent's share is held for review even once Everest's own commission stands again: nothing is paid on a
        // cancelled registration.
        var claim = (await ReadAsync<CommissionDetail>(await r.Finance.GetAsync(r.EverestUrl))).Claims.Single(c => c.Decision is null);
        await ReadAsync<CommissionDetail>(await r.Ceo.PostAsJsonAsync(
            $"/api/commissions/claims/{claim.Id}/decide", new { decision = "Restored", note = "الجامعة دفعت العمولة كاملة" }));
        var asked = await ReadAsync<PayoutResult>(await r.Finance.PostAsJsonAsync($"{r.AgentUrl}/commissions/request-payout", new { }));
        Assert.Equal((0, 1), (asked.Count, asked.Held));
        var row = Assert.Single((await ReadAsync<StaffCommissions>(await r.Finance.GetAsync($"{r.AgentUrl}/commissions"))).Rows);
        Assert.Equal((CommissionStatus.Due, true, false), (row.Status, row.RegistrationCancelled, row.CanApprove));
        Assert.Null(row.Difference);

        // Whoever enters the share can still take the unpaid one away.
        var cleared = await ReadAsync<EnrollmentView>(await r.Owner.PutAsJsonAsync($"{r.EnrollmentUrl}/commission", new { amount = (object?)null }));
        Assert.Null(cleared.Commission);
        Assert.NotNull(cleared.Cancelled);
    }

    [Fact]
    public async Task A_receipt_under_review_is_decided_first_and_a_share_already_paid_shows_as_a_difference()
    {
        var r = await RegisteredAsync("2026-11-10");
        var installment = Assert.Single(r.Enrollment.Installments);
        var asked = await ReadAsync<PayoutResult>(await r.Finance.PostAsJsonAsync($"{r.AgentUrl}/commissions/request-payout", new { }));
        Assert.Equal((1, 0), (asked.Count, asked.Held));
        await ReadAsync<PayoutResult>(await r.Ceo.PostAsJsonAsync($"{r.AgentUrl}/commissions/approve-payout", await TestMoney.PayoutAsync(factory)));

        // The agent's receipt waits for review: what it says about the payment is settled before the cancellation.
        var uploaded = await ReadAsync<AgentInstallmentRow>(
            await r.Agent.PostAsync($"/api/portal/installments/{installment.Id}/receipt", Receipt(2000)), HttpStatusCode.Created);
        var waits = await r.CancelAsync(r.Deputy);
        Assert.Equal(HttpStatusCode.Conflict, waits.StatusCode);
        Assert.Equal("receipt_pending", await CodeAsync(waits));
        Assert.Equal(ApplicationStage.Completed,
            (await ReadAsync<ApplicationDetail>(await r.Deputy.GetAsync(r.ApplicationUrl))).Application.Stage);

        await ReadAsync<AgentInstallmentRow>(await r.Finance.PostAsync($"/api/receipts/{uploaded.LatestReceipt!.Id}/confirm", null));
        await ReadAsync<ApplicationDetail>(await r.CancelAsync(r.Deputy));

        // What was paid stays on the record, and the share paid for it is a difference to review, never taken back by itself.
        var kept = Assert.Single((await ReadAsync<StudentProfile>(await r.Deputy.GetAsync(r.StudentUrl))).Enrollments);
        Assert.NotNull(kept.Cancelled);
        Assert.Equal(InstallmentStatus.Confirmed, Assert.Single(kept.Installments).Status);
        Assert.Equal(2000m, Assert.Single(kept.Paid).Amount);
        var row = Assert.Single((await ReadAsync<StaffCommissions>(await r.Finance.GetAsync($"{r.AgentUrl}/commissions"))).Rows);
        Assert.Equal((CommissionStatus.Paid, true, 500m), (row.Status, row.RegistrationCancelled, row.Difference!.Amount));
        Assert.Equal(0, (await ReadAsync<AgentReport>(await r.Ceo.GetAsync($"{r.AgentUrl}/report"))).ConfirmedInstallments);
    }

    [Fact]
    public async Task A_registration_added_by_hand_is_cancelled_with_a_reason_and_kept_like_an_applications()
    {
        var r = await RegisteredAsync("2026-12-10");
        var before = (Listed: await ListedAsync(r), Agent: await ReadAsync<AgentProfile>(await r.Ceo.GetAsync(r.AgentUrl)));

        // An old registration of the same student, entered by hand: one installment paid, two late, and a share owed.
        var universityId = await ProgramsTests.UniversityAsync(r.Ceo);
        var byHand = await ReadAsync<EnrollmentView>(await r.Finance.PostAsJsonAsync($"{r.StudentUrl}/enrollments", new
        {
            universityId,
            program = "Law",
            enrolledOn = "2026-10-01",
            installments = new[]
            {
                new { amount = 2000m, currency = "USD", dueOn = "2026-10-05" },
                new { amount = 2000m, currency = "USD", dueOn = "2026-11-10" },
                new { amount = 2000m, currency = "USD", dueOn = "2026-11-12" },
            },
        }), HttpStatusCode.Created);
        var url = $"/api/enrollments/{byHand.Id}";
        await ReadAsync<EnrollmentView>(await r.Finance.PostAsync($"/api/installments/{byHand.Installments[0].Id}/payment", Receipt(2000)));
        await ReadAsync<EnrollmentView>(await r.Owner.PutAsJsonAsync($"{url}/commission", Share(400)));
        await ReadAsync<EnrollmentView>(await r.Deputy.PostAsync($"{url}/commission/approve", null));
        Assert.Equal(before.Agent.DueCommissionCount + 1, (await ReadAsync<AgentProfile>(await r.Ceo.GetAsync(r.AgentUrl))).DueCommissionCount);
        Task<HttpResponseMessage> CancelAsync(HttpClient by, string reason = "الطالب ترك الجامعة") =>
            by.PostAsJsonAsync($"{url}/cancel", new { reason });

        // With a payment on it, it can't be removed: its way out is the documented cancellation (R01-04).
        Assert.Equal("enrollment_in_use", await CodeAsync(await r.Deputy.DeleteAsync(url)));
        // The deputy's or the CEO's, as after an application's registration: not whoever adds registrations.
        foreach (var other in new[] { r.Admissions, r.Finance, r.Owner })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await CancelAsync(other)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await CancelAsync(r.Deputy, " ")).StatusCode);

        // One made from an application is cancelled there, where its route and Everest's commission are settled.
        var theirs = await r.Deputy.PostAsJsonAsync($"{r.EnrollmentUrl}/cancel", new { reason = "الطالب ترك الجامعة" });
        Assert.Equal((HttpStatusCode.Conflict, "from_application"), (theirs.StatusCode, await CodeAsync(theirs)));

        // A receipt waiting for review is decided first, as on an application.
        var uploaded = await ReadAsync<AgentInstallmentRow>(
            await r.Agent.PostAsync($"/api/portal/installments/{byHand.Installments[1].Id}/receipt", Receipt(2000)), HttpStatusCode.Created);
        var waits = await CancelAsync(r.Deputy);
        Assert.Equal((HttpStatusCode.Conflict, "receipt_pending"), (waits.StatusCode, await CodeAsync(waits)));
        await ReadAsync<AgentInstallmentRow>(await r.Finance.PostAsync($"/api/receipts/{uploaded.LatestReceipt!.Id}/confirm", null));

        var cancelled = await ReadAsync<EnrollmentView>(await CancelAsync(r.Deputy));
        Assert.Equal("الطالب ترك الجامعة", cancelled.Cancelled!.Reason);
        Assert.False(string.IsNullOrWhiteSpace(cancelled.Cancelled.By));
        Assert.Equal((3, false), (cancelled.Installments.Count, cancelled.CanDelete));
        Assert.Equal(4000m, Assert.Single(cancelled.Paid).Amount);

        // It counts nowhere: the student and the agent stand where they stood before it was entered.
        var listed = await ListedAsync(r);
        Assert.Equal(
            (before.Listed.Universities.Count, before.Listed.Installments, before.Listed.MissingReceipts, before.Listed.NextDueOn),
            (listed.Universities.Count, listed.Installments, listed.MissingReceipts, listed.NextDueOn));
        var agent = await ReadAsync<AgentProfile>(await r.Ceo.GetAsync(r.AgentUrl));
        Assert.Equal(
            (before.Agent.MissingReceipts, before.Agent.InstallmentCount, before.Agent.DueCommissionCount),
            (agent.MissingReceipts, agent.InstallmentCount, agent.DueCommissionCount));

        // Kept as it was: nothing on it changes, and it isn't cancelled twice.
        foreach (var refused in new[]
                 {
                     await r.Finance.PostAsJsonAsync($"{url}/installments", new { amount = 900, currency = "USD", dueOn = "2027-01-10" }),
                     await r.Deputy.DeleteAsync(url),
                     await CancelAsync(r.Ceo),
                 })
        {
            Assert.Equal((HttpStatusCode.Conflict, "registration_cancelled"), (refused.StatusCode, await CodeAsync(refused)));
        }

        var kept = (await ReadAsync<StudentProfile>(await r.Deputy.GetAsync(r.StudentUrl))).Enrollments.Single(e => e.Id == byHand.Id);
        Assert.Equal((false, "الطالب ترك الجامعة"), (kept.FromApplication, kept.Cancelled!.Reason));
    }
}
