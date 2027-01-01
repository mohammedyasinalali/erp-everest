using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Students;
using Everest.Domain.Students;

namespace Everest.Api.Tests;

/// <summary>The test clock is Monday 16 Nov 2026.</summary>
[Collection(ApiCollection.Name)]
public class StudentsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static async Task<UniversityRow> UniversityAsync(HttpClient staff) =>
        await ReadAsync<UniversityRow>(
            await staff.PostAsJsonAsync("/api/universities", new { name = Unique("Uni"), country = "Turkey", city = "Istanbul" }),
            HttpStatusCode.Created);

    private static async Task<StudentProfile> StudentAsync(HttpClient staff, Guid? agentId = null) =>
        await ReadAsync<StudentProfile>(
            await staff.PostAsJsonAsync("/api/students", new
            {
                firstName = "طالب",
                lastName = $"{Guid.NewGuid():N}"[..8],
                nationality = "سوريا",
                passportNumber = TestPapers.NewPassport(),
                passportCountry = "SY",
                phone = "+90 500",
                email = (string?)null,
                agentId,
            }),
            HttpStatusCode.Created);

    private static Task<HttpResponseMessage> EnrollAsync(HttpClient staff, Guid studentId, Guid universityId, object? commission = null) =>
        staff.PostAsJsonAsync($"/api/students/{studentId}/enrollments", new
        {
            universityId,
            program = "Medicine",
            enrolledOn = "2026-09-01",
            installments = new[]
            {
                new { amount = 2000m, currency = "USD", dueOn = "2026-12-01" },
                new { amount = 2000m, currency = "USD", dueOn = "2026-10-01" },
            },
            commission,
        });

    private async Task<Guid> AgentAsync(HttpClient staff)
    {
        var created = await staff.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = Unique("وكيل"),
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
            email = (string?)null,
            contractStartsOn = (string?)null,
            contractEndsOn = (string?)null,
            notes = (string?)null,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static MultipartFormDataContent Payment(string paidOn = "2026-11-10", string amount = "2000")
    {
        var file = new ByteArrayContent("%PDF-1.4 receipt"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent
        {
            { new StringContent(paidOn), "paidOn" },
            { new StringContent(amount), "amount" },
            { new StringContent("USD"), "currency" },
            { file, "file", "decont.pdf" },
        };
    }

    [Fact]
    public async Task Only_staff_can_manage_students()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/students")).StatusCode);

        var staff = await factory.NewAgentsStaffAsync();
        var agentId = await AgentAsync(staff);
        var agent = await factory.NewUserAsync("Agent", agentId);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/students")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/universities")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/students")).StatusCode);
    }

    [Fact]
    public async Task Enrollment_with_a_plan_shows_on_the_profile_and_in_the_agent_portal()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var agentId = await AgentAsync(staff);
        var university = await UniversityAsync(staff);
        var student = await StudentAsync(staff, agentId);
        Assert.Equal(agentId, student.Agent!.Id);

        var enrollment = await ReadAsync<EnrollmentView>(
            await EnrollAsync(staff, student.Id, university.Id, new { amount = 450m, currency = "USD" }), HttpStatusCode.Created);

        // Numbered by due date: October first. October is overdue on 16 Nov.
        Assert.Equal([1, 2], enrollment.Installments.Select(i => i.Number));
        Assert.Equal(new DateOnly(2026, 10, 1), enrollment.Installments[0].DueOn);
        Assert.Equal(InstallmentStatus.AwaitingReceipt, enrollment.Installments[0].Status);
        Assert.Equal(46, enrollment.Installments[0].DaysOverdue);
        Assert.Equal(InstallmentStatus.Upcoming, enrollment.Installments[1].Status);
        Assert.Equal(4000, Assert.Single(enrollment.Total).Amount);
        Assert.Empty(enrollment.Paid);
        Assert.Equal(450, enrollment.Commission!.Amount.Amount);
        Assert.Equal(agentId, enrollment.Commission.Agent.Id);

        var profile = await ReadAsync<StudentProfile>(await staff.GetAsync($"/api/students/{student.Id}"));
        Assert.Equal(university.Name, Assert.Single(profile.Enrollments).University.Name);

        var agent = await factory.NewUserAsync("Agent", agentId);
        using var portal = JsonDocument.Parse(await agent.GetStringAsync("/api/portal/installments"));
        Assert.Equal(2, portal.RootElement.GetArrayLength());

        var list = await ReadAsync<List<StudentListItem>>(await staff.GetAsync($"/api/students?agentId={agentId}"));
        var row = Assert.Single(list);
        Assert.Equal(2, row.Installments);
        Assert.Equal(1, row.MissingReceipts);
        Assert.Equal(new DateOnly(2026, 10, 1), row.NextDueOn);
        Assert.Equal([university.Name], row.Universities);

        var missing = await ReadAsync<List<StudentListItem>>(
            await staff.GetAsync($"/api/students?filter=MissingReceipts&search={Uri.EscapeDataString(student.FullName)}"));
        Assert.Single(missing);
        var direct = await ReadAsync<List<StudentListItem>>(
            await staff.GetAsync($"/api/students?filter=Direct&search={Uri.EscapeDataString(student.FullName)}"));
        Assert.Empty(direct);
    }

    [Fact]
    public async Task Direct_students_have_no_commission()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var university = await UniversityAsync(staff);
        var student = await StudentAsync(staff);

        var refused = await EnrollAsync(staff, student.Id, university.Id, new { amount = 450m, currency = "USD" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var enrollment = await ReadAsync<EnrollmentView>(await EnrollAsync(staff, student.Id, university.Id), HttpStatusCode.Created);
        var setCommission = await staff.PutAsJsonAsync(
            $"/api/enrollments/{enrollment.Id}/commission", new { amount = new { amount = 100m, currency = "USD" } });
        Assert.Equal(HttpStatusCode.BadRequest, setCommission.StatusCode);

        var direct = await ReadAsync<List<StudentListItem>>(
            await staff.GetAsync($"/api/students?filter=Direct&search={Uri.EscapeDataString(student.FullName)}"));
        Assert.Single(direct);
    }

    [Fact]
    public async Task Installments_can_be_added_changed_and_removed_until_paid()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var university = await UniversityAsync(staff);
        var student = await StudentAsync(staff);
        var enrollment = await ReadAsync<EnrollmentView>(await EnrollAsync(staff, student.Id, university.Id), HttpStatusCode.Created);

        // Add one in between: it becomes number 2.
        enrollment = await ReadAsync<EnrollmentView>(
            await staff.PostAsJsonAsync($"/api/enrollments/{enrollment.Id}/installments",
                new { amount = 500m, currency = "USD", dueOn = "2026-11-01" }),
            HttpStatusCode.Created);
        Assert.Equal([new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)],
            enrollment.Installments.Select(i => i.DueOn));
        var november = enrollment.Installments[1];
        Assert.Equal(2, november.Number);

        // Move it to January: numbers follow.
        enrollment = await ReadAsync<EnrollmentView>(
            await staff.PutAsJsonAsync($"/api/installments/{november.Id}", new { amount = 600m, currency = "USD", dueOn = "2027-01-01" }));
        Assert.Equal(3, enrollment.Installments.Single(i => i.Id == november.Id).Number);
        Assert.Equal(600, enrollment.Installments.Single(i => i.Id == november.Id).Amount.Amount);

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsJsonAsync(
            $"/api/installments/{november.Id}", new { amount = 0m, currency = "USD", dueOn = "2027-01-01" })).StatusCode);

        // Pay October; it's locked and counted as paid.
        var october = enrollment.Installments[0];
        enrollment = await ReadAsync<EnrollmentView>(await staff.PostAsync($"/api/installments/{october.Id}/payment", Payment()));
        var paid = enrollment.Installments.Single(i => i.Id == october.Id);
        Assert.Equal(InstallmentStatus.Confirmed, paid.Status);
        Assert.False(paid.CanEdit);
        Assert.False(paid.CanDelete);
        Assert.Equal(2000, Assert.Single(enrollment.Paid).Amount);
        Assert.False(enrollment.CanDelete);

        var again = await staff.PostAsync($"/api/installments/{october.Id}/payment", Payment());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("receipt_exists", await CodeAsync(again));
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsJsonAsync(
            $"/api/installments/{october.Id}", new { amount = 1m, currency = "USD", dueOn = "2026-10-01" })).StatusCode);
        var removePaid = await staff.DeleteAsync($"/api/installments/{october.Id}");
        Assert.Equal("installment_has_receipts", await CodeAsync(removePaid));

        Assert.Equal(HttpStatusCode.BadRequest,
            (await staff.PostAsync($"/api/installments/{november.Id}/payment", Payment(paidOn: "2026-12-01"))).StatusCode);

        // Remove an unpaid one.
        enrollment = await ReadAsync<EnrollmentView>(await staff.DeleteAsync($"/api/installments/{november.Id}"));
        Assert.Equal([1, 2], enrollment.Installments.Select(i => i.Number));

        // Removing a registration is the deputy's and the CEO's (R01-04).
        var deleteEnrollment = await (await factory.AdminAsync()).DeleteAsync($"/api/enrollments/{enrollment.Id}");
        Assert.Equal("enrollment_in_use", await CodeAsync(deleteEnrollment));
        var deleteStudent = await staff.DeleteAsync($"/api/students/{student.Id}");
        Assert.Equal("has_enrollments", await CodeAsync(deleteStudent));
    }

    [Fact]
    public async Task Staff_payment_for_an_agents_student_tells_the_agent()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var agentId = await AgentAsync(staff);
        var university = await UniversityAsync(staff);
        var agent = await factory.NewUserAsync("Agent", agentId);
        var student = await StudentAsync(staff, agentId);
        var enrollment = await ReadAsync<EnrollmentView>(await EnrollAsync(staff, student.Id, university.Id), HttpStatusCode.Created);

        await ReadAsync<EnrollmentView>(await staff.PostAsync($"/api/installments/{enrollment.Installments[0].Id}/payment", Payment()));

        using var notifications = JsonDocument.Parse(await agent.GetStringAsync("/api/notifications"));
        var item = notifications.RootElement.GetProperty("items")[0];
        Assert.Equal("ReceiptConfirmed", item.GetProperty("type").GetString());
        Assert.Equal(student.FullName, item.GetProperty("data").GetProperty("student").GetString());
    }

    [Fact]
    public async Task Commission_can_be_changed_and_cleared_until_paid()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var agentId = await AgentAsync(staff);
        var university = await UniversityAsync(staff);
        var student = await StudentAsync(staff, agentId);
        var enrollment = await ReadAsync<EnrollmentView>(await EnrollAsync(staff, student.Id, university.Id), HttpStatusCode.Created);
        Assert.Null(enrollment.Commission);

        enrollment = await ReadAsync<EnrollmentView>(await staff.PutAsJsonAsync(
            $"/api/enrollments/{enrollment.Id}/commission", new { amount = new { amount = 300m, currency = "EUR" } }));
        Assert.Equal("EUR", enrollment.Commission!.Amount.Currency.ToString());

        enrollment = await ReadAsync<EnrollmentView>(await staff.PutAsJsonAsync(
            $"/api/enrollments/{enrollment.Id}/commission", new { amount = (object?)null }));
        Assert.Null(enrollment.Commission);

        await ReadAsync<EnrollmentView>(await staff.PutAsJsonAsync(
            $"/api/enrollments/{enrollment.Id}/commission", new { amount = new { amount = 300m, currency = "EUR" } }));
        var admin = await factory.AdminAsync();
        (await admin.PostAsync($"/api/enrollments/{enrollment.Id}/commission/approve", null)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/agents/{agentId}/commissions/request-payout", new { })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/agents/{agentId}/commissions/approve-payout", await TestMoney.PayoutAsync(factory, eur: 1000))).EnsureSuccessStatusCode();

        var cleared = await staff.PutAsJsonAsync($"/api/enrollments/{enrollment.Id}/commission", new { amount = (object?)null });
        Assert.Equal(HttpStatusCode.BadRequest, cleared.StatusCode);
        Assert.Equal("enrollment_in_use", await CodeAsync(await admin.DeleteAsync($"/api/enrollments/{enrollment.Id}")));
    }

    [Fact]
    public async Task Student_details_agent_and_enrollment_can_be_edited_and_removed()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var agentId = await AgentAsync(staff);
        var university = await UniversityAsync(staff);
        var other = await UniversityAsync(staff);
        var student = await StudentAsync(staff);

        var updated = await ReadAsync<StudentProfile>(await staff.PutAsJsonAsync($"/api/students/{student.Id}", new
        {
            firstName = "  ريم ",
            lastName = " الحسن",
            nationality = "الأردن",
            passportNumber = student.PassportNumber,
            passportCountry = student.PassportCountry,
            phone = (string?)null,
            email = "reem@example.com",
            agentId,
        }));
        Assert.Equal("ريم الحسن", updated.FullName);
        Assert.Equal(student.PassportNumber, updated.PassportNumber);
        Assert.Equal(agentId, updated.Agent!.Id);

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PutAsJsonAsync($"/api/students/{student.Id}", new
        {
            firstName = "x", lastName = "y", nationality = (string?)null, passportNumber = student.PassportNumber,
            passportCountry = student.PassportCountry, phone = (string?)null, email = (string?)null, agentId = Guid.NewGuid(),
        })).StatusCode);

        var enrollment = await ReadAsync<EnrollmentView>(await EnrollAsync(staff, student.Id, university.Id), HttpStatusCode.Created);
        // Admissions add the registration; changing or removing it is the deputy's and the CEO's (R01-04).
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.DeleteAsync($"/api/enrollments/{enrollment.Id}")).StatusCode);
        var admin = await factory.AdminAsync();
        enrollment = await ReadAsync<EnrollmentView>(await admin.PutAsJsonAsync($"/api/enrollments/{enrollment.Id}",
            new { universityId = other.Id, program = "Law", enrolledOn = "2026-10-01" }));
        Assert.Equal(other.Id, enrollment.University.Id);
        Assert.Equal("Law", enrollment.Program);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/enrollments/{enrollment.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await staff.DeleteAsync($"/api/students/{student.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/students/{student.Id}")).StatusCode);
    }

    /// <summary>The one field a refused request names.</summary>
    private static async Task<string?> FieldAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("errors").EnumerateObject().Select(p => p.Name).SingleOrDefault();
    }

    [Fact]
    public async Task A_registration_added_by_hand_is_dated_before_the_books_opened()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        // The books open with the first safe or account: in the tests, all of them open on 16 November.
        await TestMoney.SafeAsync(factory, 100);
        var university = await UniversityAsync(ceo);
        var student = await StudentAsync(ceo);
        var url = $"/api/students/{student.Id}/enrollments";
        object On(string day, string program = "Medicine") => new { universityId = university.Id, program, enrolledOn = day };

        // R01-02: from the day the books opened a registration comes from an application, whoever asks.
        foreach (var client in new[] { finance, ceo })
        {
            foreach (var day in new[] { "2026-11-16", "2026-12-01" })
            {
                Assert.Equal("enrolledOn", await FieldAsync(await client.PostAsJsonAsync(url, On(day))));
            }
        }

        var profile = await ReadAsync<StudentProfile>(await finance.GetAsync($"/api/students/{student.Id}"));
        Assert.Empty(profile.Enrollments);
        // The form is told the day, to ask for an earlier one.
        Assert.Equal(new DateOnly(2026, 11, 16), profile.HandRegistrationsBefore);

        // An old registration, from before the books, is still entered by hand.
        var old = await ReadAsync<EnrollmentView>(await finance.PostAsJsonAsync(url, On("2026-11-15")), HttpStatusCode.Created);

        // Correcting its date keeps it an old one; the rest of it is corrected as before.
        var registration = $"/api/enrollments/{old.Id}";
        Assert.Equal("enrolledOn", await FieldAsync(await ceo.PutAsJsonAsync(registration, On("2026-11-16"))));
        var corrected = await ReadAsync<EnrollmentView>(await ceo.PutAsJsonAsync(registration, On("2026-09-01", "Law")));
        Assert.Equal((new DateOnly(2026, 9, 1), "Law"), (corrected.EnrolledOn, corrected.Program));
    }

    [Fact]
    public async Task University_names_are_unique()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var university = await UniversityAsync(staff);

        var duplicate = await staff.PostAsJsonAsync("/api/universities", new { name = university.Name, country = "Turkey" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("duplicate_name", await CodeAsync(duplicate));

        var renamed = await ReadAsync<UniversityRow>(await staff.PutAsJsonAsync($"/api/universities/{university.Id}",
            new { name = university.Name + " 2", country = "Turkey", city = (string?)null }));
        Assert.Null(renamed.City);

        var all = await ReadAsync<List<UniversityRow>>(await staff.GetAsync("/api/universities"));
        Assert.Contains(all, u => u.Name == renamed.Name);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await staff.PostAsJsonAsync("/api/universities", new { name = "", country = "Turkey" })).StatusCode);
    }
}
