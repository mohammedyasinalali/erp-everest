using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Employees;

namespace Everest.Api.Tests;

/// <summary>Its own database: changing the weekend changes how every leave is counted.</summary>
public sealed class CalendarApiFactory : ApiFactory
{
    protected override string DatabaseName => "everest_api_calendar_test";
}

/// <summary>The test clock is Monday 16 Nov 2026.</summary>
public class CalendarTests(CalendarApiFactory factory) : IClassFixture<CalendarApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private async Task<(HttpClient Client, Guid EmployeeId)> StaffInAsync(string department)
    {
        var admin = await factory.AdminAsync();
        var staff = await factory.NewUserAsync("Staff");
        var me = (await staff.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!;
        var created = await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = $"موظف {department}", jobTitle = "x", department, phone = "1", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId = me.Id,
        });
        created.EnsureSuccessStatusCode();
        return (staff, (await created.Content.ReadFromJsonAsync<EmployeeProfile>(Json))!.Id);
    }

    [Fact]
    public async Task Hr_staff_and_admins_manage_the_calendar_others_only_read_it()
    {
        var (hr, _) = await StaffInAsync("HumanResources");
        var (sales, _) = await StaffInAsync("Sales");
        var admin = await factory.AdminAsync();

        Assert.True((await hr.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.IsHr);
        Assert.False((await sales.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.IsHr);
        Assert.True((await admin.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.IsHr);

        var read = (await sales.GetFromJsonAsync<CalendarDto>("/api/calendar", Json))!;
        Assert.False(read.CanEdit);
        Assert.True((await hr.GetFromJsonAsync<CalendarDto>("/api/calendar", Json))!.CanEdit);

        var body = new { weekendDays = new[] { "Saturday", "Sunday" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PutAsJsonAsync("/api/calendar/weekend", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await sales.PostAsJsonAsync("/api/calendar/holidays", new { name = "x", startsOn = "2026-12-01", endsOn = "2026-12-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await hr.PutAsJsonAsync("/api/calendar/weekend", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync("/api/calendar/weekend", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/calendar")).StatusCode);
    }

    [Fact]
    public async Task Holidays_and_weekend_change_how_new_leave_is_counted_not_old_leave()
    {
        var (hr, _) = await StaffInAsync("HumanResources");
        var (staff, _) = await StaffInAsync("Admissions");

        // Before any change: Mon 23 .. Fri 27 Nov = 5 working days.
        var before = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = "2026-11-23", endsOn = "2026-11-27" });
        Assert.Equal(5, (await before.Content.ReadFromJsonAsync<LeaveRow>(Json))!.WorkingDays);

        // HR: Friday + Saturday off, and a holiday on Tue 1 Dec.
        (await hr.PutAsJsonAsync("/api/calendar/weekend", new { weekendDays = new[] { "Friday", "Saturday" } })).EnsureSuccessStatusCode();
        var holiday = await hr.PostAsJsonAsync("/api/calendar/holidays", new { name = "عطلة رسمية", startsOn = "2026-12-01", endsOn = "2026-12-01" });
        Assert.Equal(HttpStatusCode.Created, holiday.StatusCode);
        var holidayId = (await holiday.Content.ReadFromJsonAsync<HolidayDto>(Json))!.Id;

        var calendar = (await staff.GetFromJsonAsync<CalendarDto>("/api/calendar", Json))!;
        Assert.Equal([DayOfWeek.Friday, DayOfWeek.Saturday], calendar.WeekendDays);
        Assert.Contains(calendar.Holidays, h => h.Id == holidayId && h.Name == "عطلة رسمية");

        // Sun 29 Nov .. Sat 5 Dec: Sun, Mon, (Tue holiday), Wed, Thu, (Fri, Sat) = 4.
        var after = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = "2026-11-29", endsOn = "2026-12-05" });
        Assert.Equal(4, (await after.Content.ReadFromJsonAsync<LeaveRow>(Json))!.WorkingDays);

        // The earlier request keeps its 5 days.
        var mine = (await staff.GetFromJsonAsync<MyLeave>("/api/me/leave", Json))!;
        Assert.Equal(5, mine.Requests.Single(r => r.StartsOn == new DateOnly(2026, 11, 23)).WorkingDays);
        Assert.Equal(9, mine.Balance.Pending);

        // Only the holiday: no working day.
        var onlyHoliday = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Sick", startsOn = "2026-12-01", endsOn = "2026-12-01" });
        Assert.Equal(HttpStatusCode.BadRequest, onlyHoliday.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await hr.DeleteAsync($"/api/calendar/holidays/{holidayId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await hr.DeleteAsync($"/api/calendar/holidays/{holidayId}")).StatusCode);
        (await hr.PutAsJsonAsync("/api/calendar/weekend", new { weekendDays = new[] { "Saturday", "Sunday" } })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Calendar_changes_are_validated()
    {
        var admin = await factory.AdminAsync();
        var allWeek = await admin.PutAsJsonAsync("/api/calendar/weekend",
            new { weekendDays = new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" } });
        var backwards = await admin.PostAsJsonAsync("/api/calendar/holidays", new { name = "x", startsOn = "2026-12-05", endsOn = "2026-12-01" });
        var noName = await admin.PostAsJsonAsync("/api/calendar/holidays", new { name = "", startsOn = "2026-12-01", endsOn = "2026-12-01" });
        var badDay = await admin.PutAsJsonAsync("/api/calendar/weekend", new { weekendDays = new[] { "Funday" } });

        Assert.Equal(HttpStatusCode.BadRequest, allWeek.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badDay.StatusCode);
    }
}
