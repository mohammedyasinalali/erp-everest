using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class CashLocationConfiguration : IEntityTypeConfiguration<CashLocation>
{
    public void Configure(EntityTypeBuilder<CashLocation> builder)
    {
        builder.ToTable("cash_locations", t => t.HasCheckConstraint("ck_cash_locations_opening", "opening_balance >= 0"));
        builder.Property(l => l.Name).HasMaxLength(CashLocation.MaxNameLength);
        builder.HasIndex(l => l.Name).IsUnique();
        builder.Property(l => l.Kind).HasEnumAsString();
        builder.Property(l => l.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(l => l.OpeningBalance).HasPrecision(18, 2);
        builder.Property(l => l.LegacyRef).HasMaxLength(CashLocation.MaxLegacyRefLength);
        // An opening balance from the old records comes in once (R08-01).
        builder.HasIndex(l => l.LegacyRef).IsUnique().HasFilter("legacy_ref IS NOT NULL");
        builder.Ignore(l => l.CountsAsLiquidity);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.HolderId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FounderEntryConfiguration : IEntityTypeConfiguration<FounderEntry>
{
    public void Configure(EntityTypeBuilder<FounderEntry> builder)
    {
        builder.ToTable("founder_entries", t => t.HasCheckConstraint("ck_founder_entries_amount", "amount > 0"));
        builder.Property(e => e.Kind).HasEnumAsString();
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(e => e.LegacyRef).HasMaxLength(Obligation.MaxLegacyRefLength);
        // An opening balance from the old records comes in once (R08-01).
        builder.HasIndex(e => e.LegacyRef).IsUnique().HasFilter("legacy_ref IS NOT NULL AND cancelled_at IS NULL");
        builder.HasIndex(e => e.MovementId).IsUnique();
        builder.Property(e => e.Note).HasMaxLength(FounderEntry.MaxNoteLength);
        builder.Property(e => e.CancelReason).HasMaxLength(FounderEntry.MaxNoteLength);
        builder.Ignore(e => e.Effect);
        builder.Ignore(e => e.Balance);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<CashMovement>().WithMany().HasForeignKey(e => e.MovementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.RecordedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CompanyAssetConfiguration : IEntityTypeConfiguration<CompanyAsset>
{
    public void Configure(EntityTypeBuilder<CompanyAsset> builder)
    {
        builder.ToTable("company_assets", t => t.HasCheckConstraint("ck_company_assets_amounts", "cost >= 0 AND value >= 0"));
        builder.Property(a => a.Kind).HasEnumAsString();
        builder.Property(a => a.Name).HasMaxLength(CompanyAsset.MaxNameLength);
        builder.Property(a => a.Place).HasMaxLength(CompanyAsset.MaxNameLength);
        builder.Property(a => a.Cost).HasPrecision(18, 2);
        builder.Property(a => a.Value).HasPrecision(18, 2);
        builder.Property(a => a.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(a => a.LegacyRef).HasMaxLength(Obligation.MaxLegacyRefLength);
        builder.HasIndex(a => a.LegacyRef).IsUnique().HasFilter("legacy_ref IS NOT NULL");
        builder.Property(a => a.Note).HasMaxLength(CompanyAsset.MaxNoteLength);
        builder.Property(a => a.RemoveReason).HasMaxLength(CompanyAsset.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.ResponsibleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.CreatedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CashMovementConfiguration : IEntityTypeConfiguration<CashMovement>
{
    public void Configure(EntityTypeBuilder<CashMovement> builder)
    {
        builder.ToTable("cash_movements", t =>
        {
            t.HasCheckConstraint("ck_cash_movements_amount", "amount > 0 AND (to_amount IS NULL OR to_amount > 0) AND usd_rate > 0");
            t.HasCheckConstraint("ck_cash_movements_ends", "from_id IS NOT NULL OR to_id IS NOT NULL");
        });
        builder.Property(m => m.Kind).HasEnumAsString();
        builder.Property(m => m.Status).HasEnumAsString();
        builder.Property(m => m.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(m => m.ToCurrency).HasConversion<string>().HasMaxLength(3);
        builder.Property(m => m.Amount).HasPrecision(18, 2);
        builder.Property(m => m.ToAmount).HasPrecision(18, 2);
        builder.Property(m => m.UsdRate).HasPrecision(18, 6);
        builder.Property(m => m.Counterparty).HasMaxLength(CashMovement.MaxTextLength);
        builder.Property(m => m.ActualRecipient).HasMaxLength(CashMovement.MaxTextLength);
        builder.Property(m => m.Description).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Property(m => m.ExceptionReason).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Property(m => m.DeclineReason).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Ignore(m => m.NeedsEvidence);
        builder.Ignore(m => m.UsdEquivalent);
        builder.Ignore(m => m.Internal);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<CashLocation>().WithMany().HasForeignKey(m => m.FromId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CashLocation>().WithMany().HasForeignKey(m => m.ToId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(m => m.EvidenceFileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(m => m.RecordedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(m => m.DecidedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CashMovement>().WithMany().HasForeignKey(m => m.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        // A movement is undone once.
        builder.HasIndex(m => m.ReversalOfId).IsUnique().HasFilter("reversal_of_id IS NOT NULL");
        builder.HasIndex(m => m.OperationOn);
        builder.Property(m => m.SpendingClass).HasEnumAsString();
        builder.HasOne<CostCentre>().WithMany().HasForeignKey(m => m.CostCentreId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Everest.Domain.Students.Enrollment>().WithMany().HasForeignKey(m => m.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => new { m.CostCentreId, m.OperationOn });
        builder.HasIndex(m => m.EnrollmentId);
    }
}

internal sealed class CashCountConfiguration : IEntityTypeConfiguration<CashCount>
{
    public void Configure(EntityTypeBuilder<CashCount> builder)
    {
        builder.ToTable("cash_counts");
        builder.Property(c => c.Status).HasEnumAsString();
        builder.Property(c => c.Expected).HasPrecision(18, 2);
        builder.Property(c => c.Counted).HasPrecision(18, 2);
        builder.Property(c => c.Difference).HasPrecision(18, 2);
        builder.Property(c => c.Resolution).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<CashLocation>().WithMany().HasForeignKey(c => c.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ResolvedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.LocationId, c.CountedOn });
    }
}

internal sealed class TreasuryCloseConfiguration : IEntityTypeConfiguration<TreasuryClose>
{
    public void Configure(EntityTypeBuilder<TreasuryClose> builder)
    {
        builder.ToTable("treasury_closes");
        builder.Property(c => c.Note).HasMaxLength(CashMovement.MaxNoteLength);
        builder.HasIndex(c => c.At);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SpendingPolicyConfiguration : IEntityTypeConfiguration<SpendingPolicy>
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public void Configure(EntityTypeBuilder<SpendingPolicy> builder)
    {
        builder.ToTable("spending_policies");
        builder.Property(p => p.Monthly)
            .HasColumnType("jsonb")
            .HasConversion(
                v => JsonSerializer.Serialize(v, Json),
                v => JsonSerializer.Deserialize<Dictionary<Currency, decimal>>(v, Json) ?? new())
            .Metadata.SetValueComparer(new ValueComparer<Dictionary<Currency, decimal>>(
                (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
                v => v.Aggregate(0, (h, kv) => HashCode.Combine(h, kv.Key, kv.Value)),
                v => new Dictionary<Currency, decimal>(v)));
        builder.HasIndex(p => p.Version).IsUnique();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.SetById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ObligationConfiguration : IEntityTypeConfiguration<Obligation>
{
    public void Configure(EntityTypeBuilder<Obligation> builder)
    {
        builder.ToTable("obligations", t =>
            t.HasCheckConstraint("ck_obligations_settled", "amount > 0 AND settled >= 0 AND settled <= amount"));
        builder.Property(o => o.Kind).HasEnumAsString();
        builder.Property(o => o.Direction).HasEnumAsString();
        builder.Property(o => o.PartyKind).HasEnumAsString();
        builder.Property(o => o.PartyName).HasMaxLength(Obligation.MaxPartyLength);
        builder.Property(o => o.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(o => o.Amount).HasPrecision(18, 2);
        builder.Property(o => o.Settled).HasPrecision(18, 2);
        builder.Property(o => o.Reason).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Property(o => o.CancelReason).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Property(o => o.LegacyRef).HasMaxLength(Obligation.MaxLegacyRefLength);
        // An opening balance from the old records comes in once (R08-01).
        builder.HasIndex(o => o.LegacyRef).IsUnique().HasFilter("legacy_ref IS NOT NULL");
        builder.Ignore(o => o.Balance);
        builder.Ignore(o => o.Status);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<CashMovement>().WithMany().HasForeignKey(o => o.OriginMovementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.CancelledById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => new { o.PartyKind, o.PartyId });
        builder.HasIndex(o => o.OriginMovementId);
        builder.Property(o => o.SpendingClass).HasEnumAsString();
        builder.HasOne<CostCentre>().WithMany().HasForeignKey(o => o.CostCentreId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Everest.Domain.Students.Enrollment>().WithMany().HasForeignKey(o => o.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => new { o.CostCentreId, o.OpenedOn });
        builder.HasIndex(o => o.EnrollmentId);
    }
}

internal sealed class AllocationConfiguration : IEntityTypeConfiguration<Allocation>
{
    public void Configure(EntityTypeBuilder<Allocation> builder)
    {
        builder.ToTable("allocations", t =>
        {
            t.HasCheckConstraint("ck_allocations_amount", "amount > 0");
            // Cash comes from a movement; an offset or a settlement from another obligation; never both.
            t.HasCheckConstraint("ck_allocations_source", "(movement_id IS NULL) <> (source_id IS NULL)");
        });
        builder.Property(a => a.Kind).HasEnumAsString();
        builder.Property(a => a.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(a => a.Amount).HasPrecision(18, 2);
        builder.Property(a => a.Note).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Property(a => a.ReverseReason).HasMaxLength(CashMovement.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<CashMovement>().WithMany().HasForeignKey(a => a.MovementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Obligation>().WithMany().HasForeignKey(a => a.SourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Obligation>().WithMany().HasForeignKey(a => a.TargetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(a => a.AuthorizationFileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.ById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.ReversedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.MovementId);
        builder.HasIndex(a => a.SourceId);
        builder.HasIndex(a => a.TargetId);
    }
}

internal sealed class CostCentreConfiguration : IEntityTypeConfiguration<CostCentre>
{
    /// <summary>The general centre, shared by the whole company, and one per department: seeded, so payments can be booked from day one.</summary>
    public static readonly (Guid Id, string Code, string Name, Everest.Domain.Employees.Department? Department)[] Seed =
    [
        (new("0193c1a0-0000-7000-8000-000000000001"), "GEN", "العام", null),
        (new("0193c1a0-0000-7000-8000-000000000002"), "MGT", "الإدارة", Everest.Domain.Employees.Department.Management),
        (new("0193c1a0-0000-7000-8000-000000000003"), "AGT", "الوكلاء", Everest.Domain.Employees.Department.Agents),
        (new("0193c1a0-0000-7000-8000-000000000004"), "ADM", "القبولات", Everest.Domain.Employees.Department.Admissions),
        (new("0193c1a0-0000-7000-8000-000000000005"), "DOC", "المستندات", Everest.Domain.Employees.Department.Documents),
        (new("0193c1a0-0000-7000-8000-000000000006"), "HR", "الموارد البشرية", Everest.Domain.Employees.Department.HumanResources),
        (new("0193c1a0-0000-7000-8000-000000000007"), "FIN", "المالية", Everest.Domain.Employees.Department.Finance),
        (new("0193c1a0-0000-7000-8000-000000000008"), "SAL", "المبيعات", Everest.Domain.Employees.Department.Sales),
        (new("0193c1a0-0000-7000-8000-000000000009"), "MKT", "التسويق", Everest.Domain.Employees.Department.Marketing),
        (new("0193c1a0-0000-7000-8000-00000000000a"), "IT", "IT", Everest.Domain.Employees.Department.IT),
    ];

    public void Configure(EntityTypeBuilder<CostCentre> builder)
    {
        builder.ToTable("cost_centres");
        builder.Property(c => c.Code).HasMaxLength(CostCentre.MaxCodeLength);
        builder.HasIndex(c => c.Code).IsUnique();
        builder.Property(c => c.Name).HasMaxLength(CostCentre.MaxNameLength);
        builder.Property(c => c.Department).HasEnumAsString();
        builder.Property(c => c.AllocationBase).HasEnumAsString();
        builder.Ignore(c => c.IsGeneral);
        builder.Property<uint>("RowVersion").IsRowVersion();
        var at = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
        builder.HasData(Seed.Select(c => new
        {
            c.Id,
            c.Code,
            c.Name,
            c.Department,
            // The acceptance rule: the general centre's spending is spread over every registration. A department's
            // waits for the management to choose its rule, and is shown apart until then.
            AllocationBase = c.Department is null ? AllocationBase.AllRegistrations : AllocationBase.NotAllocated,
            IsActive = true,
            CreatedAt = at,
            UpdatedAt = at,
        }));
    }
}

internal sealed class BudgetConfiguration : IEntityTypeConfiguration<Budget>
{
    public void Configure(EntityTypeBuilder<Budget> builder)
    {
        builder.ToTable("budgets", t => t.HasCheckConstraint("ck_budgets_amount", "amount >= 0"));
        builder.Property(b => b.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(b => b.Amount).HasPrecision(18, 2);
        builder.Property(b => b.Status).HasEnumAsString();
        builder.Property(b => b.Note).HasMaxLength(Budgets.MaxNoteLength);
        builder.Property(b => b.RejectReason).HasMaxLength(Budgets.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<CostCentre>().WithMany().HasForeignKey(b => b.CostCentreId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(b => b.ProposedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(b => b.DecidedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => new { b.Month, b.CostCentreId, b.Currency });
        // One proposal at a time per centre, month and currency.
        builder.HasIndex(b => new { b.CostCentreId, b.Month, b.Currency }).IsUnique().HasFilter("status = 'Proposed'");
    }
}

internal sealed class BudgetOverrunConfiguration : IEntityTypeConfiguration<BudgetOverrun>
{
    public void Configure(EntityTypeBuilder<BudgetOverrun> builder)
    {
        builder.ToTable("budget_overruns", t => t.HasCheckConstraint("ck_budget_overruns_amount", "amount > 0"));
        builder.Property(o => o.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(o => o.Amount).HasPrecision(18, 2);
        builder.Property(o => o.Status).HasEnumAsString();
        builder.Property(o => o.Reason).HasMaxLength(Budgets.MaxNoteLength);
        builder.Property(o => o.DecisionNote).HasMaxLength(Budgets.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasOne<CostCentre>().WithMany().HasForeignKey(o => o.CostCentreId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.RequestedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.DecidedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => new { o.Month, o.CostCentreId, o.Currency });
    }
}
