using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Startup;

/// <summary>
/// Development-only employees and leave, matching the CEO dashboard mockup ("Sara asked for two days
/// off", some people away today). Dates are relative to the day it runs, so "today" looks right.
/// </summary>
public static class DemoEmployeesSeeder
{
    public const string DemoStaffEmail = "sara@everest.local";
    public const string DemoStaffPassword = "staff-dev-pass1";
    public const string DemoHrEmail = "hiba@everest.local";
    public const string DemoHrPassword = "hr-dev-pass1";

    internal static async Task SeedAsync(IServiceProvider services, ILogger logger)
    {
        var db = services.GetRequiredService<EverestDbContext>();
        if (await db.Employees.AnyAsync())
        {
            return;
        }

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var clock = services.GetRequiredService<CompanyClock>();
        var today = clock.Today;
        var now = clock.Now;
        var admin = (await users.GetUsersInRoleAsync(Roles.Admin)).First();

        // Next Monday, so a two-day request is Mon–Tue.
        var daysToMonday = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
        var nextMonday = today.AddDays(daysToMonday == 0 ? 7 : daysToMonday);

        Employee Add(string name, string title, Department dept, string phone, DateOnly hired)
        {
            var e = new Employee(name, title, dept, phone, hired);
            db.Employees.Add(e);
            return e;
        }

        var ceo = Add(admin.FullName, "المدير التنفيذي", Department.Management, "+90 532 000 00 01", new DateOnly(2022, 1, 10));
        ceo.LinkUser(admin.Id);

        var sara = Add("سارة الأحمد", "مسؤولة قبولات", Department.Admissions, "+90 532 000 00 02", new DateOnly(2024, 3, 1));
        sara.RequestLeave(LeaveType.Annual, nextMonday, nextMonday.AddDays(1), "مناسبة عائلية", null, now.AddHours(-20), firstStep: LeaveStep.Deputy);
        sara.RequestLeave(LeaveType.Annual, new DateOnly(today.Year, 7, 6), new DateOnly(today.Year, 7, 10), "إجازة صيفية", null, now.AddMonths(-5))
            .Approve(admin.Id, LeaveReviewer.Ceo, now.AddMonths(-5));

        var omar = Add("عمر حداد", "مسؤول الوكلاء", Department.Agents, "+90 532 000 00 03", new DateOnly(2023, 6, 15));
        // Sick today (or the next working day, if this runs on a weekend).
        var workday = today;
        while (!WorkCalendar.Default.IsWorkingDay(workday))
        {
            workday = workday.AddDays(1);
        }

        omar.RequestLeave(LeaveType.Sick, workday, workday, "زكام", admin.Id, now).Approve(admin.Id, LeaveReviewer.Ceo, now);

        var lina = Add("لينا خليل", "مسؤولة مستندات", Department.Documents, "+90 532 000 00 04", new DateOnly(2024, 9, 1));
        lina.RequestLeave(LeaveType.Annual, today.AddDays(-2), today.AddDays(3), "سفر", null, now.AddDays(-20))
            .Approve(admin.Id, LeaveReviewer.Ceo, now.AddDays(-19));

        Add("كريم يوسف", "محاسب", Department.Finance, "+90 532 000 00 05", new DateOnly(2023, 2, 1));
        var hiba = Add("هبة منصور", "موارد بشرية", Department.HumanResources, "+90 532 000 00 06", new DateOnly(2025, 1, 5));
        hiba.RequestLeave(LeaveType.Unpaid, today.AddDays(14), today.AddDays(16), "أمور شخصية", null, now.AddHours(-3), firstStep: LeaveStep.Deputy);
        Add("Emre Demir", "Satış Temsilcisi", Department.Sales, "+90 532 000 00 07", new DateOnly(2025, 5, 12));
        Add("نادر سليم", "دعم تقني", Department.IT, "+90 532 000 00 08", new DateOnly(2022, 11, 1)).MarkLeft(today.AddMonths(-2));

        sara.SetSalary(new Money(42000, Currency.TRY));
        omar.SetSalary(new Money(1500, Currency.USD));
        hiba.SetSalary(new Money(40000, Currency.TRY));

        // Turkish public holidays with fixed dates (religious holidays move each year; HR adds them).
        db.PublicHolidays.AddRange(
            new PublicHoliday("عيد الجمهورية", new DateOnly(today.Year, 10, 29), new DateOnly(today.Year, 10, 29)),
            new PublicHoliday("رأس السنة", new DateOnly(today.Year + 1, 1, 1), new DateOnly(today.Year + 1, 1, 1)),
            new PublicHoliday("عيد السيادة الوطنية والطفل", new DateOnly(today.Year + 1, 4, 23), new DateOnly(today.Year + 1, 4, 23)),
            new PublicHoliday("عيد العمال", new DateOnly(today.Year + 1, 5, 1), new DateOnly(today.Year + 1, 5, 1)));

        await db.SaveChangesAsync();

        // A staff login for Hiba (HR), so the calendar settings can be tried by someone who isn't an admin.
        var hr = new ApplicationUser { FullName = hiba.FullName, Email = DemoHrEmail, UserName = DemoHrEmail, Position = Positions.Employee };
        if ((await users.CreateAsync(hr, DemoHrPassword)).Succeeded)
        {
            await users.AddToRoleAsync(hr, Roles.Staff);
            hiba.LinkUser(hr.Id);
        }

        // A staff login for Sara, so "My leave" can be tried.
        var login = new ApplicationUser { FullName = sara.FullName, Email = DemoStaffEmail, UserName = DemoStaffEmail, Position = Positions.AdmissionsOfficer };
        if ((await users.CreateAsync(login, DemoStaffPassword)).Succeeded)
        {
            await users.AddToRoleAsync(login, Roles.Staff);
            db.UserMarkets.AddRange(await db.Markets.Where(m => !m.IsFounder).Select(m => new UserMarket { UserId = login.Id, MarketId = m.Id }).ToListAsync());
            sara.LinkUser(login.Id);
            await db.SaveChangesAsync();
        }

        logger.LogWarning("Seeded demo employees. Demo staff login: {Email}", DemoStaffEmail);
    }
}
