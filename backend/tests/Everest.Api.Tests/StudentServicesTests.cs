using System.Net;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Domain.Agents;
using Everest.Api.Reports;
using Everest.Api.Students;
using Everest.Api.StudentServices;
using Everest.Domain.Students;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Student services, their cost against the student's profit, and documents held (owner spec R02-03).</summary>
[Collection(ApiCollection.Name)]
public class StudentServicesTests(ApiFactory factory)
{
    private static async Task<(StudentProfile Student, EnrollmentView Enrollment)> RegisteredAsync(HttpClient ceo, string on)
    {
        var agent = await ReadAsync<AgentProfile>(await ceo.PostAsJsonAsync("/api/agents",
            new { marketId = Market.ArabId, fullName = "وكيل خدمات", country = "Turkey", city = "Istanbul", phone = "+90 1" }), HttpStatusCode.Created);
        var student = await ReadAsync<StudentProfile>(
            await ceo.PostAsJsonAsync("/api/students", new { firstName = "طالب", lastName = "خدمات", passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId = agent.Id }), HttpStatusCode.Created);
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var enrollment = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/students/{student.Id}/enrollments",
            new { universityId, enrolledOn = on, program = "Medicine", installments = Array.Empty<object>() }), HttpStatusCode.Created);
        return (student, enrollment);
    }

    private static async Task<decimal> ServicesInAsync(HttpClient ceo, string query) =>
        (await ReadAsync<ManagementSummary>(await ceo.GetAsync($"/api/reports/management?{query}")))
        .Profit.Where(p => p.Currency.ToString() == "USD").Sum(p => p.Services);

    [Fact]
    public async Task A_free_translation_lowers_the_profit_by_its_cost_without_a_debt_on_the_student()
    {
        var ceo = await factory.AdminAsync();
        var followUp = await factory.NewUserAsync("Staff", position: "FollowUpOfficer");
        var (student, enrollment) = await RegisteredAsync(ceo, "2018-03-01");
        const string q = "period=custom&from=2018-03-01&to=2018-03-31";
        var before = await ServicesInAsync(ceo, q);

        // R02-03 acceptance: a free translation that cost 20.
        var free = await ReadAsync<ServiceRow>(await followUp.PostAsJsonAsync($"/api/students/{student.Id}/services",
            new { kind = "Translation", description = "Diploma", currency = "USD", cost = 20, price = 0 }), HttpStatusCode.Created);
        Assert.Null(free.ObligationId);
        Assert.Equal(20m, await ServicesInAsync(ceo, q) - before);
        var profit = (await ReadAsync<DetailsPage>(await ceo.GetAsync($"/api/reports/management/profit?{q}")))
            .Rows.Single(r => r.Link == $"/students/{student.Id}");
        Assert.Equal(-20m, profit.Amount!.Amount);

        // A charged visa: the student owes 150; it cost 100, so the student's profit rises by 50.
        var visa = await ReadAsync<ServiceRow>(await followUp.PostAsJsonAsync($"/api/students/{student.Id}/services",
            new { enrollmentId = enrollment.Id, kind = "Visa", currency = "USD", cost = 100, price = 150, dueOn = "2018-03-20" }), HttpStatusCode.Created);
        Assert.Equal((150m, enrollment.University.Name), (visa.Owed, visa.University));
        Assert.Equal(-30m, await ServicesInAsync(ceo, q) - before);

        // Its price is fixed once owed; the cost can change.
        Assert.Equal(HttpStatusCode.BadRequest, (await followUp.PutAsJsonAsync($"/api/student-services/{visa.Id}",
            new { enrollmentId = enrollment.Id, kind = "Visa", currency = "USD", cost = 100, price = 200 })).StatusCode);
        await ReadAsync<ServiceRow>(await followUp.PutAsJsonAsync($"/api/student-services/{visa.Id}",
            new { enrollmentId = enrollment.Id, kind = "Visa", currency = "USD", cost = 110, price = 150 }));

        // A free service that later becomes charged is owed from then on.
        var charged = await ReadAsync<ServiceRow>(await followUp.PutAsJsonAsync($"/api/student-services/{free.Id}",
            new { kind = "Translation", description = "Diploma", currency = "USD", cost = 20, price = 25 }));
        Assert.Equal(25m, charged.Owed);

        // Cancelling the visa cancels what the student owes on it, and it stops counting.
        Assert.Equal(HttpStatusCode.BadRequest, (await followUp.PostAsJsonAsync($"/api/student-services/{visa.Id}/cancel", new { reason = "" })).StatusCode);
        var cancelled = await ReadAsync<ServiceRow>(await followUp.PostAsJsonAsync($"/api/student-services/{visa.Id}/cancel", new { reason = "Visa refused" }));
        Assert.Equal((ServiceStatus.Cancelled, 0m, 0m), (cancelled.Status, cancelled.Net, cancelled.Owed));
        Assert.Equal(-5m, await ServicesInAsync(ceo, q) - before);

        var view = await ReadAsync<StudentServicesView>(await followUp.GetAsync($"/api/students/{student.Id}/services"));
        Assert.Equal(2, view.Services.Count);
        Assert.Equal(-5m, view.Net.Single().Amount);
    }

    [Fact]
    public async Task Services_follow_their_status_and_documents_are_given_back()
    {
        var ceo = await factory.AdminAsync();
        var followUp = await factory.NewUserAsync("Staff", position: "FollowUpOfficer");
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var (student, _) = await RegisteredAsync(ceo, "2018-05-01");
        var me = (await followUp.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json))!.Id;

        var residence = await ReadAsync<ServiceRow>(await followUp.PostAsJsonAsync($"/api/students/{student.Id}/services",
            new { kind = "Residence", assignedToId = me, dueOn = "2018-06-01", currency = "USD", cost = 0, price = 0 }), HttpStatusCode.Created);
        Assert.True(residence.Late);
        Assert.Contains((await ReadAsync<ServiceWorklist>(await followUp.GetAsync("/api/student-services?mine=true"))).Services, s => s.Id == residence.Id);

        var done = await ReadAsync<ServiceRow>(await followUp.PostAsJsonAsync($"/api/student-services/{residence.Id}/status", new { status = "Done" }));
        Assert.Equal(ServiceStatus.Done, done.Status);
        Assert.NotNull(done.DoneOn);
        Assert.False(done.Late);
        Assert.DoesNotContain((await ReadAsync<ServiceWorklist>(await followUp.GetAsync("/api/student-services"))).Services, s => s.Id == residence.Id);

        // Documents held for the student, due back and given back.
        var passport = await ReadAsync<DocumentRow>(await followUp.PostAsJsonAsync($"/api/students/{student.Id}/documents",
            new { item = "Original passport", receivedOn = "2018-05-02", heldById = me, returnDue = "2018-05-20" }), HttpStatusCode.Created);
        Assert.True(passport.Overdue);
        Assert.Equal(HttpStatusCode.BadRequest, (await followUp.PostAsJsonAsync($"/api/students/{student.Id}/documents",
            new { item = "Diploma", receivedOn = "2018-05-02", returnDue = "2018-05-01" })).StatusCode);
        var returned = await ReadAsync<DocumentRow>(await followUp.PostAsJsonAsync($"/api/document-custody/{passport.Id}/return", new { on = "2018-05-25" }));
        Assert.Equal((new DateOnly(2018, 5, 25), false), (returned.ReturnedOn, returned.Overdue));
        Assert.Equal(HttpStatusCode.BadRequest, (await followUp.PostAsJsonAsync($"/api/document-custody/{passport.Id}/return", new { })).StatusCode);

        // A student with services on record is kept.
        Assert.Equal(HttpStatusCode.Conflict, (await ceo.DeleteAsync($"/api/students/{student.Id}")).StatusCode);

        // Anyone who sees the student sees the services; only the follow-up team changes them.
        Assert.Equal(HttpStatusCode.OK, (await consultant.GetAsync($"/api/students/{student.Id}/services")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PostAsJsonAsync($"/api/students/{student.Id}/services",
            new { kind = "Flight", currency = "USD", cost = 0, price = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/student-services")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PostAsJsonAsync($"/api/document-custody/{passport.Id}/return", new { })).StatusCode);
    }
}
