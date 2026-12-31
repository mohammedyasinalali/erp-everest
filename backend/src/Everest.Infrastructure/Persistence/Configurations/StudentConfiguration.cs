using Everest.Domain.Students;
using Everest.Domain.Agents;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> builder)
    {
        builder.ToTable("students");
        builder.Property(s => s.FullName).HasMaxLength(200);
        builder.Property(s => s.FirstName).HasMaxLength(200);
        builder.Property(s => s.LastName).HasMaxLength(200);
        builder.Property(s => s.Nationality).HasMaxLength(100);
        builder.Property(s => s.PassportNumber).HasMaxLength(50);
        builder.Property(s => s.PassportCountry).HasMaxLength(2).IsFixedLength();
        builder.Property(s => s.PassportKey).HasMaxLength(50);
        // EVR-00013, as in the company's own sheets: EVR for Everest, then the student's number.
        builder.Property(s => s.Code).HasMaxLength(20)
            .HasDefaultValueSql("next_student_code()")
            .ValueGeneratedOnAdd();
        builder.HasIndex(s => s.Code).IsUnique();

        // One person, one file: the same passport from the same country can't be entered twice.
        builder.HasIndex(s => new { s.PassportCountry, s.PassportKey })
            .IsUnique()
            .HasFilter("passport_key IS NOT NULL")
            .HasDatabaseName("ux_students_passport");
        // The old files' student ID (ST-…): one student per old code, so an import never makes them twice.
        builder.Property(s => s.LegacyCode).HasMaxLength(50);
        builder.HasIndex(s => s.LegacyCode).IsUnique().HasFilter("legacy_code IS NOT NULL");
        builder.Property(s => s.Phone).HasMaxLength(40);
        builder.Property(s => s.Email).HasMaxLength(254);
        builder.Property(s => s.Gender).HasEnumAsString();
        builder.Property(s => s.Degree).HasEnumAsString();
        builder.Property(s => s.FatherName).HasMaxLength(200);
        builder.Property(s => s.MotherName).HasMaxLength(200);
        builder.HasOne(s => s.Agent).WithMany().HasForeignKey(s => s.AgentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => s.FullName);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.ResponsibleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(s => s.Responsibles).WithOne().HasForeignKey(r => r.StudentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(s => s.Responsibles).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StudentResponsibleConfiguration : IEntityTypeConfiguration<StudentResponsible>
{
    public void Configure(EntityTypeBuilder<StudentResponsible> builder)
    {
        builder.ToTable("student_responsibles", t => t.HasCheckConstraint(
            "ck_student_responsibles_dates", "ended_at IS NULL OR ended_at >= started_at"));
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.SetById).OnDelete(DeleteBehavior.Restrict);

        // One employee responsible at a time.
        builder.HasIndex(r => r.StudentId).IsUnique().HasFilter("ended_at IS NULL").HasDatabaseName("ux_student_responsibles_current");
    }
}

internal sealed class EnrollmentConfiguration : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> builder)
    {
        builder.ToTable("enrollments");
        builder.Property(e => e.Program).HasMaxLength(200);
        builder.HasOne(e => e.Student).WithMany().HasForeignKey(e => e.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.University).WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(e => e.Installments).WithOne(i => i.Enrollment).HasForeignKey(i => i.EnrollmentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Installments).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(e => e.CanBeDeleted);
        builder.HasOne(e => e.Commission).WithOne(c => c.Enrollment).HasForeignKey<Commission>(c => c.EnrollmentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.CreditedOwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.CreditedOwnerId);
        builder.Property(e => e.CancelReason).HasMaxLength(Enrollment.MaxCancelReasonLength);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.CancelledById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.CancelledById);
        builder.Ignore(e => e.IsCancelled);
    }
}

internal sealed class InstallmentConfiguration : IEntityTypeConfiguration<Installment>
{
    public void Configure(EntityTypeBuilder<Installment> builder)
    {
        builder.ToTable("installments", t => t.HasCheckConstraint("ck_installments_number", "number > 0"));
        builder.MapMoney(i => i.Amount, "amount");
        // Numbers are unique per enrollment through a DEFERRABLE constraint added in the migration
        // (AddStudentManagement), so renumbering after a change can't trip over itself mid-save.
        builder.HasIndex(i => i.EnrollmentId);
        builder.HasIndex(i => i.DueOn);
        builder.HasMany(i => i.Receipts).WithOne(r => r.Installment).HasForeignKey(r => r.InstallmentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(i => i.Receipts).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(i => i.LatestReceipt);
        builder.Ignore(i => i.HasLiveReceipt);
    }
}

internal sealed class PaymentReceiptConfiguration : IEntityTypeConfiguration<PaymentReceipt>
{
    public void Configure(EntityTypeBuilder<PaymentReceipt> builder)
    {
        builder.ToTable("payment_receipts", t =>
        {
            t.HasCheckConstraint("ck_payment_receipts_rejection_reason", "status <> 'Rejected' OR rejection_reason IS NOT NULL");
            t.HasCheckConstraint(
                "ck_payment_receipts_review",
                "(status = 'Pending') = (reviewed_at IS NULL AND reviewed_by_id IS NULL)");
        });
        builder.MapMoney(r => r.AmountPaid, "amount_paid");
        // PostgreSQL's xmin as an optimistic concurrency token: two staff reviewing the same
        // receipt at once can't both win.
        builder.Property<uint>("Version").IsRowVersion();
        builder.Property(r => r.Status).HasEnumAsString();
        builder.Property(r => r.RejectionReason).HasMaxLength(500);
        builder.HasOne(r => r.File).WithMany().HasForeignKey(r => r.FileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.FileId).IsUnique();
        builder.HasIndex(r => r.Status);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Agent>().WithMany().HasForeignKey(r => r.AgentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.AgentId);

        // At most one live (pending or confirmed) receipt per installment; rejected ones are kept as history.
        builder.HasIndex(r => r.InstallmentId)
            .IsUnique()
            .HasFilter("status IN ('Pending', 'Confirmed')")
            .HasDatabaseName("ux_payment_receipts_one_live_per_installment");
        builder.HasIndex(r => new { r.InstallmentId, r.SubmittedAt });
    }
}

internal sealed class CommissionConfiguration : IEntityTypeConfiguration<Commission>
{
    public void Configure(EntityTypeBuilder<Commission> builder)
    {
        builder.ToTable("commissions", t =>
        {
            t.HasCheckConstraint("ck_commissions_paid_on", "(status = 'Paid') = (paid_on IS NOT NULL)");
            t.HasCheckConstraint("ck_commissions_settled", "settled >= 0 AND settled <= amount");
        });
        builder.MapMoney(c => c.Amount, "amount");
        builder.Property(c => c.Settled).HasPrecision(18, 2);
        builder.Ignore(c => c.Remaining);
        builder.Ignore(c => c.DiffersFromAgreed);
        builder.Property(c => c.AgreedAmount).HasPrecision(18, 2);
        builder.Property(c => c.AgreedCurrency).HasEnumAsString();
        builder.Property(c => c.AgreedKind).HasEnumAsString();
        builder.Property(c => c.AgreedRate).HasPrecision(18, 2);
        builder.Property(c => c.DifferenceReason).HasMaxLength(Everest.Domain.Agents.AgentRate.MaxNoteLength);
        builder.HasIndex(c => c.ObligationId).IsUnique();
        builder.HasOne<Everest.Domain.Treasury.Obligation>().WithMany().HasForeignKey(c => c.ObligationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.Status).HasEnumAsString();
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasOne(c => c.Agent).WithMany().HasForeignKey(c => c.AgentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.EnrollmentId).IsUnique();
        builder.HasIndex(c => new { c.AgentId, c.Status });
        builder.Ignore(c => c.IsOpen);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.EnteredById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.PayoutRequestedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.PayoutApprovedById).OnDelete(DeleteBehavior.Restrict);
    }
}
