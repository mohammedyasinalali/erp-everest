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
