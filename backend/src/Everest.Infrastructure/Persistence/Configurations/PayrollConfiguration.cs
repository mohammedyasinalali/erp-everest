using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Domain.Employees;
using Everest.Domain.Payroll;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class PayContractConfiguration : IEntityTypeConfiguration<PayContract>
{
    public void Configure(EntityTypeBuilder<PayContract> builder)
    {
        builder.ToTable("pay_contracts", t =>
            t.HasCheckConstraint("ck_pay_contracts_terms", "monthly_amount >= 0 AND (monthly_amount > 0 OR share_percent IS NOT NULL) AND monthly_drawing >= 0 "
                + "AND (share_percent IS NOT NULL OR (monthly_drawing = 0 AND guarantee IS NULL)) AND pay_delay_days BETWEEN 1 AND 15"));
        builder.Property(c => c.MonthlyAmount).HasPrecision(18, 2);
        builder.Property(c => c.MonthlyDrawing).HasPrecision(18, 2);
        builder.Property(c => c.SharePercent).HasPrecision(5, 2);
        builder.Property(c => c.ShareBasis).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property(c => c.Guarantee).HasPrecision(18, 2);
        builder.Property(c => c.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(c => c.Approval).HasEnumAsString();
        builder.Property(c => c.Note).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property(c => c.DecisionNote).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<Employee>().WithMany().HasForeignKey(c => c.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.DecidedById).OnDelete(DeleteBehavior.Restrict);
        // One approved version per employee and day.
        builder.HasIndex(c => new { c.EmployeeId, c.EffectiveFrom }).IsUnique().HasFilter("approval = 'Approved'");
    }
}

internal sealed class PayItemConfiguration : IEntityTypeConfiguration<PayItem>
{
    public void Configure(EntityTypeBuilder<PayItem> builder)
    {
        builder.ToTable("pay_items", t => t.HasCheckConstraint("ck_pay_items_amount", "amount > 0"));
        builder.Property(i => i.Kind).HasEnumAsString();
        builder.Property(i => i.Amount).HasPrecision(18, 2);
        builder.Property(i => i.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(i => i.Approval).HasEnumAsString();
        builder.Property(i => i.Note).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property(i => i.DisputeNote).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property(i => i.DecisionNote).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property(i => i.Calculation).HasColumnType("jsonb").HasConversion(
            c => JsonSerializer.Serialize(c, JsonSerializerOptions.Default),
            c => JsonSerializer.Deserialize<ShareCalculation>(c, JsonSerializerOptions.Default));
        builder.Ignore(i => i.Counts);
        builder.Ignore(i => i.Effect);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<Employee>().WithMany().HasForeignKey(i => i.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Payslip>().WithMany().HasForeignKey(i => i.PayslipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(i => i.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(i => i.DecidedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => new { i.Month, i.EmployeeId });
    }
}

internal sealed class PayslipConfiguration : IEntityTypeConfiguration<Payslip>
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public void Configure(EntityTypeBuilder<Payslip> builder)
    {
        builder.ToTable("payslips");
        builder.Property(p => p.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(p => p.Gross).HasPrecision(18, 2);
        builder.Property(p => p.Deductions).HasPrecision(18, 2);
        builder.Property(p => p.Net).HasPrecision(18, 2);
        builder.Ignore(p => p.Lines);
        builder.Property<List<PayLine>>("_lines")
            .HasColumnName("lines")
            .HasColumnType("jsonb")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .HasConversion(
                v => JsonSerializer.Serialize(v, Json),
                v => JsonSerializer.Deserialize<List<PayLine>>(v, Json) ?? new())
            .Metadata.SetValueComparer(new ValueComparer<List<PayLine>>(
                (a, b) => a!.SequenceEqual(b!),
                v => v.Aggregate(0, (h, l) => HashCode.Combine(h, l)),
                v => v.ToList()));
        builder.HasOne<Employee>().WithMany().HasForeignKey(p => p.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Obligation>().WithMany().HasForeignKey(p => p.ObligationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.ClosedById).OnDelete(DeleteBehavior.Restrict);
        // One payslip per employee and month: a closed month is never recomputed.
        builder.HasIndex(p => new { p.EmployeeId, p.Month }).IsUnique();
    }
}

internal sealed class PayAdjustmentConfiguration : IEntityTypeConfiguration<PayAdjustment>
{
    public void Configure(EntityTypeBuilder<PayAdjustment> builder)
    {
        builder.ToTable("pay_adjustments", t => t.HasCheckConstraint("ck_pay_adjustments_amount", "amount <> 0"));
        builder.Property(a => a.Amount).HasPrecision(18, 2);
        builder.Property(a => a.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(a => a.Approval).HasEnumAsString();
        builder.Property(a => a.Reason).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property(a => a.DecisionNote).HasMaxLength(PayContract.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<Payslip>().WithMany().HasForeignKey(a => a.PayslipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Obligation>().WithMany().HasForeignKey(a => a.ObligationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.DecidedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PayrollMonthConfiguration : IEntityTypeConfiguration<PayrollMonth>
{
    public void Configure(EntityTypeBuilder<PayrollMonth> builder)
    {
        builder.ToTable("payroll_months");
        builder.HasIndex(m => m.Month).IsUnique();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(m => m.ClosedById).OnDelete(DeleteBehavior.Restrict);
    }
}
