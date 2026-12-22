using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

/// <summary>
/// One agent with every installment situation, as of the fixed test date (16 Nov 2026):
/// <list type="bullet">
/// <item>Omar   — due 5 Nov, receipt pending review (USD 2,100)</item>
/// <item>Yusuf  — due 1 Oct, no receipt → missing, 46 days overdue</item>
/// <item>Rahaf  — due 1 Nov, receipt rejected → missing again, 15 days overdue</item>
/// <item>Layan  — due 1 Sep, confirmed</item>
/// <item>Omar   — due 5 Dec, upcoming</item>
/// </list>
/// Commissions: USD 450 + USD 400 due, EUR 300 due, USD 400 paid. One contract document.
/// </summary>
internal sealed record AgentScenario(
    Guid AgentId,
    string AgentName,
    Guid PendingReceiptId,
    Guid PendingReceiptFileId,
    Guid ConfirmedReceiptId)
{
    public static readonly byte[] ReceiptBytes = "%PDF-1.4 test receipt"u8.ToArray();

    public static async Task<AgentScenario> CreateAsync(ApiFactory factory, string? name = null)
    {
        return await factory.WithServicesAsync(async services =>
        {
            var db = services.GetRequiredService<EverestDbContext>();
            var storage = services.GetRequiredService<IFileStorage>();
            var reviewer = await db.Users.Select(u => u.Id).FirstAsync();
            var at = new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

            async Task<StoredFile> FileAsync()
            {
                var key = $"test/{Guid.NewGuid():N}.pdf";
                await storage.SaveAsync(key, new MemoryStream(ReceiptBytes));
                return new StoredFile("decont.pdf", "application/pdf", ReceiptBytes.Length, key);
            }

            var suffix = Guid.NewGuid().ToString("N")[..8];
            var agent = new Agent(name ?? $"وكيل {suffix}", "Turkey", "Istanbul", "+90 500 000 00 00");
            agent.MoveTo(await db.ArabMarketAsync());
            var university = new University($"Test University {suffix}", "Turkey");
            Enrollment Enroll(string student, DateOnly on)
            {
                var s = new Student(student, agent);
                var e = new Enrollment(s, university, on);
                db.AddRange(s, e);
                return e;
            }

            var omar = Enroll("عمر الشامي", new DateOnly(2026, 11, 2));
            var yusuf = Enroll("يوسف كردي", new DateOnly(2026, 9, 1));
            var rahaf = Enroll("رهف منصور", new DateOnly(2026, 10, 15));
            var layan = Enroll("ليان سعيد", new DateOnly(2026, 8, 20));

            var pending = omar.AddInstallment(Usd(2100), new DateOnly(2026, 11, 5))
                .SubmitReceipt(new DateOnly(2026, 11, 14), Usd(2100), await FileAsync(), at);
            omar.AddInstallment(Usd(2100), new DateOnly(2026, 12, 5));
            yusuf.AddInstallment(Usd(1600), new DateOnly(2026, 10, 1));
            rahaf.AddInstallment(new Money(1900, Currency.EUR), new DateOnly(2026, 11, 1))
                .SubmitReceipt(new DateOnly(2026, 10, 30), new Money(1900, Currency.EUR), await FileAsync(), at.AddDays(-14))
                .Reject("الصورة مو واضحة", reviewer, at.AddDays(-13));
            var confirmed = layan.AddInstallment(Usd(1600), new DateOnly(2026, 9, 1))
                .SubmitReceipt(new DateOnly(2026, 8, 30), Usd(1600), await FileAsync(), at.AddDays(-77));
            confirmed.Confirm(reviewer, at.AddDays(-76));

            omar.SetCommission(Usd(450));
            yusuf.SetCommission(Usd(400));
            rahaf.SetCommission(new Money(300, Currency.EUR));
            layan.SetCommission(Usd(400)).MarkPaid(new DateOnly(2026, 9, 1));

            db.AddRange(agent, university);
            db.Add(new AgentDocument(agent, AgentDocumentType.AgencyContract, "عقد الوكالة", await FileAsync()));
            await db.SaveChangesAsync();

            return new AgentScenario(agent.Id, agent.FullName, pending.Id, pending.FileId, confirmed.Id);
        });
    }

    private static Money Usd(decimal amount) => new(amount, Currency.USD);
}
