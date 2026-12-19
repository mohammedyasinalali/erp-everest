using Everest.Api.Common;
using Everest.Domain.Documents;
using Everest.Domain.Files;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Startup;

/// <summary>
/// Development-only documents, as in the documents mockup. Runs after the agents and employees, and
/// dates are relative to the day it runs, so every state shows up.
/// </summary>
public static class DemoDocumentsSeeder
{
    internal static async Task SeedAsync(IServiceProvider services, ILogger logger)
    {
        var db = services.GetRequiredService<EverestDbContext>();
        if (await db.Documents.AnyAsync())
        {
            return;
        }

        var storage = services.GetRequiredService<IFileStorage>();
        var today = services.GetRequiredService<CompanyClock>().Today;
        var admin = (await services.GetRequiredService<UserManager<ApplicationUser>>().GetUsersInRoleAsync(Roles.Admin)).First();

        async Task AddAsync(Document document, string fileName, DateOnly startsOn, DateOnly? endsOn)
        {
            var key = $"demo/{Guid.CreateVersion7():N}.pdf";
            var bytes = DemoDataSeeder.DemoPdf(fileName);
            await storage.SaveAsync(key, new MemoryStream(bytes));
            document.AddVersion(startsOn, endsOn, new StoredFile(fileName, "application/pdf", bytes.Length, key), admin.Id);
        }

        var rent = Document.ForParty(DocumentCategory.Company, "عقد إيجار المكتب", "شركة العقارات");
        await AddAsync(rent, "rent-old.pdf", today.AddYears(-2), today.AddYears(-1));
        await AddAsync(rent, "rent.pdf", today.AddYears(-1), today.AddDays(8));

        var hosting = Document.ForParty(DocumentCategory.Company, "عقد استضافة", "شركة الاستضافة");
        await AddAsync(hosting, "hosting.pdf", today.AddMonths(-13), today.AddDays(-20));

        var university = Document.ForUniversity(
            "اتفاقية تسجيل طلاب", await db.Universities.SingleAsync(u => u.Name == "Istanbul Medipol University"));
        await AddAsync(university, "medipol.pdf", today.AddMonths(-3), today.AddMonths(21));

        var employee = Document.ForEmployee("عقد عمل دوام كامل", await db.Employees.SingleAsync(e => e.FullName == "كريم يوسف"));
        await AddAsync(employee, "karim-contract.pdf", today.AddMonths(-11), today.AddDays(25));

        var laptop = Document.ForParty(DocumentCategory.Handover, "محضر تسليم لابتوب", "لينا خليل");
        await AddAsync(laptop, "laptop.pdf", today.AddMonths(-2), null);

        var info = Document.ForCompany("ملف معلومات الشركة");
        await AddAsync(info, "company.pdf", new DateOnly(2019, 6, 1), null);

        var receipt = Document.Receipt("إيصال دفعة جماعية");
        await AddAsync(receipt, "batch-receipt.pdf", today.AddDays(-3), null);

        db.Documents.AddRange(rent, hosting, university, employee, laptop, info, receipt);
        await db.SaveChangesAsync();
        logger.LogInformation("Seeded demo documents.");
    }
}
