using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Infrastructure.Tests;

[Collection(DatabaseCollection.Name)]
public class AgentsSchemaTests(DatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 10, 0, 0, TimeSpan.Zero);

    private async Task<Guid> CreateStaffUserAsync()
    {
        await using var db = fixture.CreateContext();
        var email = $"staff-{Guid.NewGuid():N}@everest.test";
        var user = new ApplicationUser
        {
            FullName = "موظف",
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static StoredFile NewFile() => new("decont.jpg", "image/jpeg", 2048, $"receipts/{Guid.NewGuid()}");

    /// <summary>Saves an agent with one student, enrollment and installment; returns the ids.</summary>
    private async Task<(Guid AgentId, Guid EnrollmentId, Guid InstallmentId)> SeedAsync()
    {
        await using var db = fixture.CreateContext();
        var agent = new Agent("أحمد العلي", "Turkey", "Istanbul", "+90 532 000 12 34");
        agent.SetContract(new DateOnly(2026, 7, 12), new DateOnly(2027, 6, 30));
        var university = new University($"Bahçeşehir {Guid.NewGuid():N}", "Turkey", "Istanbul");
        var student = new Student("عمر الشامي", agent);
        var enrollment = new Enrollment(student, university, new DateOnly(2026, 9, 1), "Computer Engineering");
        var installment = enrollment.AddInstallment(new Money(2100, Currency.USD), new DateOnly(2026, 11, 5));
        enrollment.AddInstallment(new Money(2100, Currency.USD), new DateOnly(2026, 12, 5));
        enrollment.SetCommission(new Money(450, Currency.USD));

        db.AddRange(agent, university, student, enrollment);
        db.Add(new AgentDocument(agent, AgentDocumentType.AgencyContract, "عقد الوكالة", NewFile()));
        await db.SaveChangesAsync();
        return (agent.Id, enrollment.Id, installment.Id);
    }

    [Fact]
    public async Task Full_agent_graph_round_trips()
    {
        var (agentId, enrollmentId, _) = await SeedAsync();

        await using var db = fixture.CreateContext();
        var enrollment = await db.Enrollments
            .Include(e => e.Student).ThenInclude(s => s.Agent)
            .Include(e => e.University)
            .Include(e => e.Installments)
            .Include(e => e.Commission)
            .SingleAsync(e => e.Id == enrollmentId);

        Assert.Equal(agentId, enrollment.Student.AgentId);
        Assert.Equal(new DateOnly(2027, 6, 30), enrollment.Student.Agent!.ContractEndsOn);
        Assert.Equal([1, 2], enrollment.Installments.Select(i => i.Number).Order());
        Assert.All(enrollment.Installments, i => Assert.Equal(new Money(2100, Currency.USD), i.Amount));
        Assert.Equal(new Money(450, Currency.USD), enrollment.Commission!.Amount);
        Assert.Equal(CommissionStatus.Due, enrollment.Commission.Status);
        Assert.Equal(agentId, enrollment.Commission.AgentId);

        var document = await db.AgentDocuments.Include(d => d.File).SingleAsync(d => d.AgentId == agentId);
        Assert.Equal(AgentDocumentType.AgencyContract, document.Type);
        Assert.Equal("image/jpeg", document.File.ContentType);
    }

    [Fact]
    public async Task Installments_can_swap_numbers_in_one_save()
    {
        var (_, enrollmentId, firstId) = await SeedAsync();

        await using (var db = fixture.CreateContext())
        {
            var enrollment = await db.Enrollments.Include(e => e.Installments).ThenInclude(i => i.Receipts)
                .SingleAsync(e => e.Id == enrollmentId);
            var first = enrollment.Installments.Single(i => i.Id == firstId);
            // Move the first installment after the second: numbers 1 and 2 swap.
            enrollment.ChangeInstallment(first, first.Amount, new DateOnly(2027, 1, 5));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var numbers = await db.Installments.Where(i => i.EnrollmentId == enrollmentId)
                .OrderBy(i => i.DueOn).Select(i => new { i.Id, i.Number }).ToListAsync();
            Assert.Equal([1, 2], numbers.Select(n => n.Number));
            Assert.Equal(firstId, numbers[1].Id);
        }
    }

    [Fact]
    public async Task Duplicate_installment_numbers_are_refused_at_commit()
    {
        var (_, enrollmentId, _) = await SeedAsync();

        await using var db = fixture.CreateContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE installments SET number = 1 WHERE enrollment_id = {enrollmentId}"));
        Assert.Equal("ux_installments_enrollment_number", ex.ConstraintName);
    }

    [Fact]
    public async Task Enums_and_currencies_are_stored_as_readable_text()
    {
        var (agentId, _, _) = await SeedAsync();

        await using var db = fixture.CreateContext();
        var row = await db.Database
            .SqlQuery<string>($"SELECT c.amount_currency || ':' || c.status || ':' || a.status AS \"Value\" FROM commissions c JOIN agents a ON a.id = c.agent_id WHERE a.id = {agentId}")
            .SingleAsync();
        Assert.Equal("USD:Due:Active", row);
    }

    [Fact]
    public async Task Created_and_updated_timestamps_are_set()
    {
        var (agentId, _, _) = await SeedAsync();

        await using var db = fixture.CreateContext();
        var agent = await db.Agents.SingleAsync(a => a.Id == agentId);
        Assert.NotEqual(default, agent.CreatedAt);
        var created = agent.CreatedAt;

        agent.Suspend();
        await db.SaveChangesAsync();
        Assert.Equal(created, agent.CreatedAt);
        Assert.True(agent.UpdatedAt >= created);
    }

    [Fact]
    public async Task Receipt_review_cycle_persists_with_history()
    {
        var (_, _, installmentId) = await SeedAsync();
        var reviewer = await CreateStaffUserAsync();

        await using (var db = fixture.CreateContext())
        {
            var installment = await db.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);
            var first = installment.SubmitReceipt(new DateOnly(2026, 11, 4), new Money(2100, Currency.USD), NewFile(), Now);
            await db.SaveChangesAsync();

            first.Reject("الصورة مو واضحة", reviewer, Now.AddHours(1));
            installment.SubmitReceipt(new DateOnly(2026, 11, 4), new Money(2100, Currency.USD), NewFile(), Now.AddHours(2));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var installment = await db.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);
            Assert.Equal(2, installment.Receipts.Count);
            Assert.Equal(InstallmentStatus.PendingReview, installment.StatusOn(new DateOnly(2026, 11, 16)));
            Assert.Equal("الصورة مو واضحة", installment.Receipts.Single(r => r.Status == ReceiptStatus.Rejected).RejectionReason);

            installment.LatestReceipt!.Confirm(reviewer, Now.AddHours(3));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var installment = await db.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);
            Assert.Equal(InstallmentStatus.Confirmed, installment.StatusOn(new DateOnly(2026, 11, 16)));
            Assert.All(installment.Receipts, r => Assert.Equal(reviewer, r.ReviewedById));
        }
    }

    [Fact]
    public async Task Database_blocks_a_second_live_receipt_even_if_the_app_misses_it()
    {
        var (_, _, installmentId) = await SeedAsync();

        // Two requests racing: each loads the installment before the other's receipt is saved.
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var a = await first.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);
        var b = await second.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);

        a.SubmitReceipt(new DateOnly(2026, 11, 4), new Money(2100, Currency.USD), NewFile(), Now);
        b.SubmitReceipt(new DateOnly(2026, 11, 4), new Money(2100, Currency.USD), NewFile(), Now);
        await first.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal("ux_payment_receipts_one_live_per_installment", pg.ConstraintName);
    }

    [Fact]
    public async Task Database_rejects_a_paid_commission_without_a_paid_date()
    {
        var (_, enrollmentId, _) = await SeedAsync();

        await using var db = fixture.CreateContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE commissions SET status = 'Paid' WHERE enrollment_id = {enrollmentId}"));
        Assert.Equal("ck_commissions_paid_on", ex.ConstraintName);
    }

    [Fact]
    public async Task An_agent_with_students_cannot_be_deleted()
    {
        var (agentId, _, _) = await SeedAsync();

        await using var db = fixture.CreateContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"DELETE FROM agents WHERE id = {agentId}"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
    }

    [Fact]
    public async Task Database_rejects_a_reviewed_receipt_without_a_reviewer()
    {
        var (_, _, installmentId) = await SeedAsync();

        await using var db = fixture.CreateContext();
        var installment = await db.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);
        var receipt = installment.SubmitReceipt(new DateOnly(2026, 11, 4), new Money(2100, Currency.USD), NewFile(), Now);
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE payment_receipts SET status = 'Confirmed' WHERE id = {receipt.Id}"));
        Assert.Equal("ck_payment_receipts_review", ex.ConstraintName);
    }

    [Fact]
    public async Task Each_agent_can_have_only_one_login()
    {
        var (agentId, _, _) = await SeedAsync();

        await using var db = fixture.CreateContext();
        foreach (var n in new[] { 1, 2 })
        {
            var email = $"agent{n}-{Guid.NewGuid():N}@everest.test";
            db.Users.Add(new ApplicationUser { FullName = "وكيل", Email = email, UserName = email, AgentId = agentId });
        }

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(ex.InnerException).SqlState);
    }

    [Fact]
    public async Task Two_staff_reviewing_the_same_receipt_at_once_cannot_both_win()
    {
        var (_, _, installmentId) = await SeedAsync();
        var reviewer = await CreateStaffUserAsync();
        Guid receiptId;
        await using (var db = fixture.CreateContext())
        {
            var installment = await db.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);
            receiptId = installment.SubmitReceipt(new DateOnly(2026, 11, 4), new Money(2100, Currency.USD), NewFile(), Now).Id;
            await db.SaveChangesAsync();
        }

        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var a = await first.PaymentReceipts.SingleAsync(r => r.Id == receiptId);
        var b = await second.PaymentReceipts.SingleAsync(r => r.Id == receiptId);

        a.Confirm(reviewer, Now);
        b.Reject("late", reviewer, Now);
        await first.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Times_with_any_offset_are_stored_as_utc()
    {
        var (_, _, installmentId) = await SeedAsync();
        var istanbul = new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.FromHours(3));
        Guid receiptId;
        await using (var db = fixture.CreateContext())
        {
            var installment = await db.Installments.Include(i => i.Receipts).Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleAsync(i => i.Id == installmentId);
            receiptId = installment.SubmitReceipt(new DateOnly(2026, 11, 4), new Money(2100, Currency.USD), NewFile(), istanbul).Id;
            await db.SaveChangesAsync();
        }

        await using var read = fixture.CreateContext();
        var stored = await read.PaymentReceipts.SingleAsync(r => r.Id == receiptId);
        Assert.Equal(istanbul, stored.SubmittedAt);
        Assert.Equal(TimeSpan.Zero, stored.SubmittedAt.Offset);
    }
}
