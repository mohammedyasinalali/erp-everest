using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Attendance;
using Everest.Api.Auth;
using Everest.Api.Employees;
using Everest.Api.Notifications;
using Everest.Api.Search;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

/// <summary>R09-01: schedules set by the manager, trial attendance, and the manual fallback. The clock is a Monday, 12:00.</summary>
[Collection(ApiCollection.Name)]
public class AttendanceTests(ApiFactory factory)
{
    private const string Today = "2026-11-16";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(expected == response.StatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task IsAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending, string? code = null)
    {
        var response = await sending;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"{response.StatusCode}: {body}");
        if (code is not null)
        {
            Assert.Contains($"\"{code}\"", body);
        }
    }

    private static async Task<Guid> MeAsync(HttpClient client) => (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

    private async Task<(HttpClient Client, Guid Id)> EmployeeAsync(Guid? managerId, string role = "Staff", string position = "SalesConsultant")
    {
        var admin = await factory.AdminAsync();
        var client = await factory.NewUserAsync(role, position: position);
        var profile = await ReadAsync<EmployeeProfile>(await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = $"موظف {Guid.NewGuid():N}"[..14], jobTitle = "x", department = "Sales", phone = "1", hiredOn = "2025-01-01",
            annualLeaveDays = 14, userId = await MeAsync(client), managerId,
        }), HttpStatusCode.Created);
        return (client, profile.Id);
    }

    private static object Shifts(string start, string end, string from = Today, int breakMinutes = 60) => new
    {
        effectiveFrom = from,
        breakMinutes,
        days = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" }.Select(day => new { day, startsAt = start, endsAt = end }),
    };

    private static Task<HttpResponseMessage> ScheduleAsync(HttpClient manager, Guid employeeId, object body) =>
        manager.PostAsJsonAsync($"/api/attendance/employees/{employeeId}/schedules", body);

    private static async Task<MyAttendance> MineAsync(HttpClient client) => await ReadAsync<MyAttendance>(await client.GetAsync("/api/me/attendance"));

    private static async Task<TeamAttendance> TeamAsync(HttpClient client) => await ReadAsync<TeamAttendance>(await client.GetAsync("/api/attendance/team"));

    private static async Task<NavCounts> CountsAsync(HttpClient client) => await ReadAsync<NavCounts>(await client.GetAsync("/api/nav/counts"));

    private static Task<HttpResponseMessage> DecideAsync(HttpClient manager, Guid employeeId, string matter, bool approve, string? note = null) =>
        manager.PostAsJsonAsync($"/api/attendance/employees/{employeeId}/days/{Today}/decide", new { matter, approve, note });

    [Fact]
    public async Task Only_the_manager_the_deputy_and_the_ceo_reach_an_employees_attendance()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (employee, id) = await EmployeeAsync(await MeAsync(manager));

        foreach (var outsider in new[]
                 {
                     employee, await factory.NewUserAsync("Staff", position: "AdmissionsManager"), await factory.NewUserAsync("Staff", position: "Hospitality"),
                     await factory.NewUserAsync("Staff", position: "Marketing"),
                 })
        {
            await IsAsync(HttpStatusCode.NotFound, outsider.GetAsync($"/api/attendance/employees/{id}"));
            await IsAsync(HttpStatusCode.NotFound, ScheduleAsync(outsider, id, Shifts("09:00", "18:00")));
            await IsAsync(HttpStatusCode.NotFound, outsider.PutAsJsonAsync(
                $"/api/attendance/employees/{id}/days/{Today}", new { checkedInAt = "2026-11-16T09:00:00", breakMinutes = 0, note = "x" }));
            await IsAsync(HttpStatusCode.NotFound, DecideAsync(outsider, id, "Late", true));
            Assert.Empty((await TeamAsync(outsider)).Members);
            Assert.Null((await CountsAsync(outsider)).AttendanceRequests);
        }

        foreach (var reviewer in new[] { manager, deputy, ceo })
        {
            await IsAsync(HttpStatusCode.OK, reviewer.GetAsync($"/api/attendance/employees/{id}"));
            Assert.Contains((await TeamAsync(reviewer)).Members, m => m.Id == id);
            Assert.NotNull((await CountsAsync(reviewer)).AttendanceRequests);
        }

        // The deputy sees neither the CEO's nor decides on their own.
        var (secondCeo, ceoRecord) = await EmployeeAsync(null, "Admin", "Ceo");
        var (otherDeputy, ownRecord) = await EmployeeAsync(null, "Admin", "Deputy");
        await IsAsync(HttpStatusCode.NotFound, deputy.GetAsync($"/api/attendance/employees/{ceoRecord}"));
        await IsAsync(HttpStatusCode.NotFound, otherDeputy.GetAsync($"/api/attendance/employees/{ownRecord}"));
        await IsAsync(HttpStatusCode.OK, secondCeo.GetAsync($"/api/attendance/employees/{ceoRecord}"));
    }

    [Fact]
    public async Task Changing_the_shift_keeps_what_was_recorded()
    {
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (employee, id) = await EmployeeAsync(await MeAsync(manager));
        await IsAsync(HttpStatusCode.OK, ScheduleAsync(manager, id, Shifts("09:00", "18:00")));
        await IsAsync(HttpStatusCode.NoContent, employee.PostAsync("/api/me/attendance/check-in", null));

        await IsAsync(HttpStatusCode.OK, ScheduleAsync(manager, id, Shifts("13:00", "22:00")));
        var schedules = await ReadAsync<List<ScheduleRow>>(await ScheduleAsync(manager, id, Shifts("10:00", "19:00", "2026-11-18")));
        Assert.Equal([new DateOnly(2026, 11, 18), new DateOnly(2026, 11, 16)], schedules.Select(s => s.EffectiveFrom));
        await IsAsync(HttpStatusCode.BadRequest, ScheduleAsync(manager, id, Shifts("10:00", "19:00", "2026-11-15")), "effectiveFrom");

        var row = Assert.Single((await ReadAsync<EmployeeAttendance>(await manager.GetAsync($"/api/attendance/employees/{id}"))).Days, d => d.Day == new DateOnly(2026, 11, 16));
        Assert.Equal(new TimeOnly(9, 0), row.Shift!.StartsAt);
        Assert.Equal(180, row.LateMinutes);

        var mine = await MineAsync(employee);
        Assert.Equal(new TimeOnly(13, 0), mine.Schedule!.Days[0].StartsAt);
        Assert.Equal(new DateOnly(2026, 11, 18), mine.NextSchedule!.EffectiveFrom);
    }

    [Fact]
    public async Task Lateness_waits_for_review_and_changes_no_pay()
    {
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (employee, id) = await EmployeeAsync(await MeAsync(manager));
        await IsAsync(HttpStatusCode.OK, ScheduleAsync(manager, id, Shifts("09:00", "18:00")));
        await IsAsync(HttpStatusCode.BadRequest, employee.PostAsJsonAsync($"/api/me/attendance/{Today}/excuse", new { matter = "Late", excuse = "زحمة" }), "matter");
        await IsAsync(HttpStatusCode.NoContent, employee.PostAsync("/api/me/attendance/check-in", null));

        var waiting = Assert.Single((await TeamAsync(manager)).Review);
        Assert.Equal([AttendanceMatter.Late], waiting.Day.Undecided);
        Assert.Empty(waiting.Day.Requests);

        await IsAsync(HttpStatusCode.BadRequest, employee.PostAsJsonAsync($"/api/me/attendance/{Today}/excuse", new { matter = "Late", excuse = " " }), "excuse");
        await IsAsync(HttpStatusCode.NoContent, employee.PostAsJsonAsync($"/api/me/attendance/{Today}/excuse", new { matter = "Late", excuse = "زحمة" }));
        await IsAsync(HttpStatusCode.Conflict, employee.PostAsJsonAsync($"/api/me/attendance/{Today}/excuse", new { matter = "Late", excuse = "زحمة" }), "already_asked");
        var told = Assert.Single((await manager.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items, n => n.Type == NotificationType.AttendanceRequested);
        Assert.Equal($"/attendance/employees/{id}?month=2026-11", told.Link);

        Assert.Equal(1, (await CountsAsync(manager)).AttendanceRequests);
        await IsAsync(HttpStatusCode.BadRequest, DecideAsync(manager, id, "Late", false), "note");
        await IsAsync(HttpStatusCode.NoContent, DecideAsync(manager, id, "Late", false, "كل يوم زحمة"));
        await IsAsync(HttpStatusCode.Conflict, DecideAsync(manager, id, "Late", true), "already_decided");
        Assert.Empty((await TeamAsync(manager)).Review);
        Assert.Equal(0, (await CountsAsync(manager)).AttendanceRequests);
        Assert.Equal(AttendanceDecision.Rejected, Assert.Single((await MineAsync(employee)).Current!.Requests).Status);
        Assert.Contains((await employee.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items, n => n.Type == NotificationType.AttendanceDecided);

        Assert.False(await factory.WithDbAsync(db => db.PayItems.AnyAsync(i => i.EmployeeId == id)));
    }

    [Fact]
    public async Task The_buttons_follow_one_another()
    {
        var (employee, _) = await EmployeeAsync(null);
        Task<HttpResponseMessage> Press(string button) => employee.PostAsync($"/api/me/attendance/{button}", null);

        Assert.Equal(AttendanceStep.CheckIn, (await MineAsync(employee)).Step);
        await IsAsync(HttpStatusCode.Conflict, Press("check-out"), "not_checked_in");
        await IsAsync(HttpStatusCode.NoContent, Press("check-in"));
        await IsAsync(HttpStatusCode.Conflict, Press("check-in"), "already_checked_in");
        await IsAsync(HttpStatusCode.Conflict, Press("break/end"), "not_now");
        await IsAsync(HttpStatusCode.NoContent, Press("break/start"));
        Assert.Equal(AttendanceStep.OnBreak, (await MineAsync(employee)).Step);
        await IsAsync(HttpStatusCode.NoContent, Press("check-out"));
        var mine = await MineAsync(employee);
        Assert.Equal(AttendanceStep.Done, mine.Step);
        Assert.Equal(new DateTime(2026, 11, 16, 12, 0, 0), mine.Current!.CheckedInAt);
        await IsAsync(HttpStatusCode.Conflict, Press("check-in"), "already_checked_in");

        var unlinked = await factory.NewUserAsync("Staff", position: "Marketing");
        await IsAsync(HttpStatusCode.NotFound, unlinked.GetAsync("/api/me/attendance"), "no_employee_record");
        await IsAsync(HttpStatusCode.NotFound, unlinked.PostAsync("/api/me/attendance/check-in", null), "no_employee_record");
    }

    [Fact]
    public async Task Times_can_be_entered_or_corrected_by_hand()
    {
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (employee, id) = await EmployeeAsync(await MeAsync(manager));
        await IsAsync(HttpStatusCode.OK, ScheduleAsync(manager, id, Shifts("06:00", "11:00", breakMinutes: 0)));
        Assert.Equal(AttendanceState.Absent, (await MineAsync(employee)).Current!.State);

        var url = $"/api/attendance/employees/{id}/days/{Today}";
        await IsAsync(HttpStatusCode.BadRequest, manager.PutAsJsonAsync(url, new { checkedInAt = "2026-11-16T06:00:00", checkedOutAt = "2026-11-16T11:00:00", breakMinutes = 0 }), "note");
        await IsAsync(HttpStatusCode.BadRequest, manager.PutAsJsonAsync(url, new { checkedInAt = "2026-11-16T13:00:00", breakMinutes = 0, note = "x" }), "checkedInAt");
        // A time sent with a zone is still read as the company's.
        await IsAsync(HttpStatusCode.NoContent, manager.PutAsJsonAsync(url, new { checkedInAt = "2026-11-16T06:30:00Z", checkedOutAt = "2026-11-16T11:00:00Z", breakMinutes = 15, note = "النت كان مقطوع" }));
        var row = (await MineAsync(employee)).Current!;
        Assert.Equal((AttendanceState.Present, 30, 255, "النت كان مقطوع"), (row.State, row.LateMinutes, row.WorkedMinutes, row.Note));
        Assert.NotNull(row.EnteredBy);

        // The employee asks to correct it; the times change only once the manager approves.
        var asked = new { checkedInAt = "2026-11-16T06:00:00Z", checkedOutAt = "2026-11-16T11:00:00Z", breakMinutes = 0, note = "كنت موجود من الستة" };
        await IsAsync(HttpStatusCode.NoContent, employee.PostAsJsonAsync($"/api/me/attendance/{Today}/correction", asked));
        await IsAsync(HttpStatusCode.Conflict, employee.PostAsJsonAsync($"/api/me/attendance/{Today}/correction", asked), "already_asked");
        Assert.Equal(30, (await MineAsync(employee)).Current!.LateMinutes);
        await IsAsync(HttpStatusCode.NoContent, DecideAsync(manager, id, "Correction", true));
        row = (await MineAsync(employee)).Current!;
        Assert.Equal((0, 300), (row.LateMinutes, row.WorkedMinutes));
        Assert.Empty((await TeamAsync(manager)).Review);

        await IsAsync(HttpStatusCode.BadRequest, employee.PostAsJsonAsync("/api/me/attendance/2026-11-17/correction", asked), "day");
        await IsAsync(HttpStatusCode.BadRequest, manager.GetAsync($"/api/attendance/employees/{id}?month=2026-13"), "month");
    }
}
