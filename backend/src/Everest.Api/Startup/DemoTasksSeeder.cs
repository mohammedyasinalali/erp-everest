using Everest.Api.Common;
using Everest.Domain.Employees;
using Everest.Domain.Tasks;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Startup;

/// <summary>A few tasks for the demo: some overdue, one waiting for approval, some done, across departments.</summary>
internal static class DemoTasksSeeder
{
    internal static async Task SeedAsync(IServiceProvider services, ILogger logger)
    {
        var db = services.GetRequiredService<EverestDbContext>();
        if (await db.Tasks.AnyAsync())
        {
            return;
        }

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await users.GetUsersInRoleAsync(Roles.Admin)).OrderBy(u => u.CreatedAt).FirstOrDefault();
        var sara = await users.FindByEmailAsync(DemoEmployeesSeeder.DemoStaffEmail);
        var hiba = await users.FindByEmailAsync(DemoEmployeesSeeder.DemoHrEmail);
        if (admin is null || sara is null || hiba is null)
        {
            return;
        }

        var clock = services.GetRequiredService<CompanyClock>();
        var today = clock.Today;
        var ahmad = await db.Agents.Where(a => a.FullName == "أحمد العلي").Select(a => (Guid?)a.Id).FirstOrDefaultAsync();
        var lana = await db.Students.Where(s => s.FullName == "لانا خوري").Select(s => (Guid?)s.Id).FirstOrDefaultAsync();

        WorkTask Add(string title, Department department, ApplicationUser assignee, int dueInDays, TaskPriority priority = TaskPriority.Normal,
            bool approval = false, Guid? student = null, Guid? agent = null, string? description = null)
        {
            var task = new WorkTask(title, department, admin.Id, assignee.Id, today.AddDays(dueInDays), priority, approval);
            task.Update(title, description, department, assignee.Id, today.AddDays(dueInDays), priority, approval, student, agent);
            db.Tasks.Add(task);
            return task;
        }

        Add("اتصل بأحمد العلي بخصوص ديكونت يوسف كردي", Department.Agents, sara, -2, TaskPriority.High, agent: ahmad);
        Add("جهّز عقد الوكالة الجديد لمراد يلماز", Department.Documents, sara, -1);
        Add("راجع أسعار جامعة ميديبول للسنة الجاية", Department.Admissions, sara, 3);
        Add("رتّب أوراق إقامة لانا خوري", Department.Documents, sara, 5, student: lana,
            description: "صورة الجواز، قبول الجامعة، وإيصال الدفع.");
        Add("جدول إجازات شهر كانون الأول", Department.HumanResources, hiba, 2, approval: true);
        var done = Add("حدّث ملفات الموظفين الجدد", Department.HumanResources, hiba, -5);
        done.Complete(hiba.Id, clock.Now.AddDays(-4));
        var reviewed = Add("أرسل تقرير العمولات الشهري", Department.Agents, sara, -3, approval: true);
        reviewed.Complete(sara.Id, clock.Now.AddDays(-1));
        var agentsDone = Add("أضف الوكيلة سلمى ناصر للنظام", Department.Agents, sara, -10);
        agentsDone.Complete(sara.Id, clock.Now.AddDays(-9));

        await db.SaveChangesAsync();
        logger.LogInformation("Demo tasks added");
    }
}
