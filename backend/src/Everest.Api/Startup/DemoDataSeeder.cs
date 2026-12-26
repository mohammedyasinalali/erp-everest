using System.Text;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Notifications;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Startup;

/// <summary>
/// Fills an empty development database with the agents, students and receipts shown in the
/// approved mockups, so the screens can be tried right away. Never runs unless Seed:DemoData is true.
/// </summary>
public static class DemoDataSeeder
{
    public const string DemoAgentEmail = "ahmad@agent.local";
    public const string DemoAgentPassword = "agent-dev-pass1";

    private static readonly DateTimeOffset UploadedAt = new(2026, 11, 16, 9, 30, 0, TimeSpan.FromHours(3));

    internal static async Task SeedAsync(IServiceProvider services, ILogger logger)
    {
        var db = services.GetRequiredService<EverestDbContext>();
        if (await db.Agents.AnyAsync())
        {
            return;
        }

        var storage = services.GetRequiredService<IFileStorage>();
        var reviewer = (await services.GetRequiredService<UserManager<ApplicationUser>>().GetUsersInRoleAsync(Roles.Admin))
            .FirstOrDefault()?.Id ?? throw new InvalidOperationException("Seed the admin before demo data.");

        var bahcesehir = new University("Bahçeşehir University", "Turkey", "Istanbul");
        var aydin = new University("Istanbul Aydın University", "Turkey", "Istanbul");
        var medipol = new University("Istanbul Medipol University", "Turkey", "Istanbul");
        var ozyegin = new University("Özyeğin University", "Turkey", "Istanbul");
        db.Universities.AddRange(bahcesehir, aydin, medipol, ozyegin);
        var arab = await db.Markets.SingleAsync(m => m.Id == Market.ArabId);
        var turkmen = await db.Markets.SingleAsync(m => m.Id == Market.TurkmenId);

        async Task<StoredFile> FileAsync(string name, string contentType = "application/pdf")
        {
            var key = $"demo/{Guid.CreateVersion7():N}{Path.GetExtension(name)}";
            var bytes = contentType == "application/pdf" ? DemoPdf(name) : DemoPng;
            await storage.SaveAsync(key, new MemoryStream(bytes));
            return new StoredFile(name, contentType, bytes.Length, key);
        }

        // ── Ahmad: the agent shown in detail in the mockups ──────────────────────────
        var ahmad = new Agent("أحمد العلي", "تركيا", "إسطنبول", "+90 532 000 12 34", "ahmad@example.com");
        ahmad.SetContract(new DateOnly(2026, 7, 12), new DateOnly(2027, 6, 30));
        ahmad.MoveTo(arab);
        ahmad.SetFirstOwner(reviewer, reviewer, UploadedAt.AddDays(-150));
        db.Agents.Add(ahmad);
        db.AgentContacts.Add(new AgentContact(ahmad.Id, "هدى العلي", "قسم القبولات", "+90 532 000 12 35", "huda@example.com"));
        db.AgentContacts.Add(new AgentContact(ahmad.Id, "ماهر سليم", "المحاسبة", "+90 532 000 12 36", null));

        var omar = Enroll(db, new Student("عمر الشامي", ahmad), bahcesehir, new DateOnly(2026, 11, 2));
        var yusuf = Enroll(db, new Student("يوسف كردي", ahmad), aydin, new DateOnly(2026, 9, 1));
        var layan = Enroll(db, new Student("ليان سعيد", ahmad), medipol, new DateOnly(2026, 11, 1));
        var rahaf = Enroll(db, new Student("رهف منصور", ahmad), ozyegin, new DateOnly(2026, 10, 15));

        var yusufSep = yusuf.AddInstallment(Usd(1600), new DateOnly(2026, 9, 1));
        yusufSep.SubmitReceipt(new DateOnly(2026, 8, 30), Usd(1600), await FileAsync("decont-yusuf-sep.pdf"), UploadedAt.AddDays(-78))
            .Confirm(reviewer, UploadedAt.AddDays(-77));
        yusuf.AddInstallment(Usd(1600), new DateOnly(2026, 10, 1));
        layan.AddInstallment(Usd(1600), new DateOnly(2026, 11, 1));
        omar.AddInstallment(Usd(2100), new DateOnly(2026, 11, 5))
            .SubmitReceipt(new DateOnly(2026, 11, 14), Usd(2100), await FileAsync("decont-omar.png", "image/png"), UploadedAt);
        omar.AddInstallment(Usd(2100), new DateOnly(2026, 12, 5));
        rahaf.AddInstallment(new Money(1900, Currency.EUR), new DateOnly(2026, 11, 1))
            .SubmitReceipt(new DateOnly(2026, 10, 30), new Money(1900, Currency.EUR), await FileAsync("decont-rahaf.png", "image/png"), UploadedAt.AddDays(-15))
            .Reject("الصورة مو واضحة", reviewer, UploadedAt.AddDays(-14));

        omar.SetCommission(Usd(450));
        layan.SetCommission(Usd(400));
        rahaf.SetCommission(Usd(300));
        yusuf.SetCommission(Usd(400)).MarkPaid(new DateOnly(2026, 9, 1));

        db.AgentDocuments.AddRange(
            new AgentDocument(ahmad, AgentDocumentType.AgencyContract, "عقد الوكالة", await FileAsync("agency-contract.pdf")),
            new AgentDocument(ahmad, AgentDocumentType.IdentityDocument, "صورة الهوية", await FileAsync("id.png", "image/png")),
            new AgentDocument(ahmad, AgentDocumentType.CommercialRegistration, "سجل تجاري", await FileAsync("commercial-registration.pdf")),
            new AgentDocument(ahmad, AgentDocumentType.PayoutReceipt, "إيصال استلام #1042", await FileAsync("receipt-1042.pdf")));

        // ── The other agents in the list ─────────────────────────────────────────────
        var rami = AddAgent(db, arab, "رامي حداد", "تركيا", "غازي عنتاب", "+90 342 000 00 11");
        var ramiStudent = Enroll(db, new Student("سامر يوسف", rami), aydin, new DateOnly(2026, 9, 10));
        ramiStudent.AddInstallment(Usd(1600), new DateOnly(2026, 11, 10))
            .SubmitReceipt(new DateOnly(2026, 11, 9), Usd(1600), await FileAsync("decont-samer.pdf"), UploadedAt.AddHours(-3));
        ramiStudent.SetCommission(Usd(640));

        var nour = AddAgent(db, arab, "نور الخطيب", "الأردن", "عمّان", "+962 79 000 0000");
        var nourStudent = Enroll(db, new Student("هبة النجار", nour), medipol, new DateOnly(2026, 9, 20));
        nourStudent.AddInstallment(new Money(1800, Currency.EUR), new DateOnly(2026, 10, 20));
        nourStudent.SetCommission(new Money(980, Currency.EUR));

        var murat = AddAgent(db, turkmen, "مراد يلماز", "تركيا", "أنقرة", "+90 312 000 00 22");
        // Contract ending soon, so the dashboard's "contracts ending" reminder has something to show.
        murat.SetContract(new DateOnly(2025, 12, 1), services.GetRequiredService<Everest.Api.Common.CompanyClock>().Today.AddDays(14));
        var muratStudent = Enroll(db, new Student("Mehmet Kaya", murat), ozyegin, new DateOnly(2026, 10, 1));
        muratStudent.AddInstallment(new Money(65000, Currency.TRY), new DateOnly(2026, 11, 3))
            .SubmitReceipt(new DateOnly(2026, 11, 3), new Money(65000, Currency.TRY), await FileAsync("dekont-mehmet.pdf"), UploadedAt.AddDays(-1));
        muratStudent.SetCommission(new Money(21500, Currency.TRY));

        var salma = AddAgent(db, arab, "سلمى ناصر", "لبنان", "بيروت", "+961 3 000 000");
        var salmaStudent = Enroll(db, new Student("كريم حداد", salma), bahcesehir, new DateOnly(2026, 9, 5));
        salmaStudent.AddInstallment(Usd(2100), new DateOnly(2026, 9, 5))
            .SubmitReceipt(new DateOnly(2026, 9, 4), Usd(2100), await FileAsync("decont-karim.pdf"), UploadedAt.AddDays(-72))
            .Confirm(reviewer, UploadedAt.AddDays(-71));
        salmaStudent.SetCommission(Usd(720));

        var khaled = AddAgent(db, arab, "خالد العمر", "العراق", "بغداد", "+964 770 000 0000");
        khaled.Suspend();
        Enroll(db, new Student("علي حسن", khaled), aydin, new DateOnly(2026, 2, 1));

        // ── The fees catalog agents browse ─────────────────────────────────────────────
        DemoProgramsSeeder.Seed(db, new[] { bahcesehir, aydin, medipol, ozyegin }.ToDictionary(u => u.Name));

        // ── Students who came to the company directly (no agent, no commission) ─────
        var lana = new Student("لانا خوري");
        lana.UpdateDetails("سوريا", "+90 555 111 22 33", "lana@example.com");
        lana.SetPassport("N0123456", "SY");
        var lanaMed = Enroll(db, lana, medipol, new DateOnly(2026, 9, 15), "طب الأسنان");
        lanaMed.AddInstallment(Usd(3000), new DateOnly(2026, 9, 15))
            .RecordPayment(new DateOnly(2026, 9, 14), Usd(3000), await FileAsync("decont-lana.pdf"), reviewer, UploadedAt.AddDays(-60));
        lanaMed.AddInstallment(Usd(3000), new DateOnly(2026, 11, 15));
        lanaMed.AddInstallment(Usd(3000), new DateOnly(2027, 2, 15));

        var majd = new Student("مجد العبدالله");
        majd.UpdateDetails("الأردن", "+962 79 111 2222", null);
        var majdEng = Enroll(db, majd, ozyegin, new DateOnly(2026, 10, 1), "هندسة البرمجيات");
        majdEng.AddInstallment(new Money(4500, Currency.EUR), new DateOnly(2026, 12, 1));

        await db.SaveChangesAsync();
        // What the agents are owed shows in the treasury too.
        await Commissions.AgentDebts.OpenAsync(db, await db.Commissions.ToListAsync(),
            services.GetRequiredService<Everest.Api.Common.CompanyClock>().Today, reviewer);
        await db.SaveChangesAsync();

        // A login for Ahmad so the agent portal can be tried too.
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var login = new ApplicationUser { FullName = ahmad.FullName, Email = DemoAgentEmail, UserName = DemoAgentEmail, AgentId = ahmad.Id };
        if ((await users.CreateAsync(login, DemoAgentPassword)).Succeeded)
        {
            await users.AddToRoleAsync(login, Roles.Agent);
        }

        // A few notifications so the bell has something to show (one read, the rest new).
        db.Notifications.Add(new Notification(reviewer, NotificationType.ReceiptUploaded,
            new() { ["agent"] = ahmad.FullName, ["student"] = "عمر الشامي", ["amount"] = "2100", ["currency"] = "USD" },
            $"/agents/{ahmad.Id}"));
        db.Notifications.Add(new Notification(reviewer, NotificationType.ReceiptUploaded,
            new() { ["agent"] = murat.FullName, ["student"] = "Mehmet Kaya", ["amount"] = "65000", ["currency"] = "TRY" },
            $"/agents/{murat.Id}"));
        if (login.Id != Guid.Empty && await db.Users.AnyAsync(u => u.Id == login.Id))
        {
            db.Notifications.Add(new Notification(login.Id, NotificationType.ReceiptRejected,
                new() { ["student"] = "رهف منصور", ["amount"] = "1900", ["currency"] = "EUR", ["reason"] = "الصورة مو واضحة" },
                "/portal/installments"));
            var paid = new Notification(login.Id, NotificationType.CommissionsPaid,
                new() { ["count"] = "1", ["total"] = "400 USD" }, "/portal/commissions");
            paid.MarkRead(UploadedAt);
            db.Notifications.Add(paid);
        }

        await db.SaveChangesAsync();

        logger.LogWarning("Seeded demo agents data. Demo agent login: {Email}", DemoAgentEmail);
    }

    private static Money Usd(decimal amount) => new(amount, Currency.USD);

    private static Agent AddAgent(EverestDbContext db, Market market, string name, string country, string city, string phone)
    {
        var agent = new Agent(name, country, city, phone);
        agent.MoveTo(market);
        agent.SetContract(new DateOnly(2026, 1, 1), new DateOnly(2027, 12, 31));
        db.Agents.Add(agent);
        return agent;
    }

    private static Enrollment Enroll(EverestDbContext db, Student student, University university, DateOnly on, string? program = null)
    {
        var enrollment = new Enrollment(student, university, on, program);
        db.Students.Add(student);
        db.Enrollments.Add(enrollment);
        return enrollment;
    }

    /// <summary>A one-page PDF with the file name printed on it.</summary>
    internal static byte[] DemoPdf(string title)
    {
        var text = $"Everest demo file: {title}".Replace("(", "").Replace(")", "");
        var stream = $"BT /F1 18 Tf 60 760 Td ({text}) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {stream.Length} >>\nstream\n{stream}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(sb.Length);
            sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = sb.Length;
        sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            sb.Append($"{offset:D10} 00000 n \n");
        }

        sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    /// <summary>A small light-blue PNG standing in for a photographed receipt.</summary>
    private static readonly byte[] DemoPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAADAAAAAgCAIAAADbtmxLAAAAMUlEQVR42u3OoQ0AAAgDsP1/Kg6L4guCaNIDmup5JUJCQkJCQkJCQkJCQkJCQkJClxaYev7xezHPGQAAAABJRU5ErkJggg==");
}
