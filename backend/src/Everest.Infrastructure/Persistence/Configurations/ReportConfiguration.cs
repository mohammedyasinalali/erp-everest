using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Domain.Common;
using Everest.Domain.Reports;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class SeasonConfiguration : IEntityTypeConfiguration<Season>
{
    public void Configure(EntityTypeBuilder<Season> builder)
    {
        builder.ToTable("seasons", t => t.HasCheckConstraint("ck_seasons_dates", "ends_on > starts_on AND target > 0"));
        builder.Property(s => s.Name).HasMaxLength(Season.MaxNameLength);
        builder.HasIndex(s => s.Name).IsUnique();
        builder.HasIndex(s => s.StartsOn);
    }
}

internal sealed class DailyReportConfiguration : IEntityTypeConfiguration<DailyReport>
{
    public void Configure(EntityTypeBuilder<DailyReport> builder)
    {
        builder.ToTable("daily_reports");
        builder.Property(r => r.Trigger).HasEnumAsString();
        builder.Property(r => r.Content).HasColumnType("jsonb");
        builder.Property(r => r.DeliveryError).HasMaxLength(500);
        builder.Ignore(r => r.Delivered);
        builder.Property<uint>("RowVersion").IsRowVersion();
        // One report per company day, however many times the scheduler wakes up (R12-03).
        builder.HasIndex(r => r.Date).IsUnique();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.GeneratedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.ToTable("alerts");
        builder.Property(a => a.Kind).HasEnumAsString();
        builder.Property(a => a.Link).HasMaxLength(300);
        builder.Property(a => a.Data)
            .HasColumnType("jsonb")
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null) ?? new())
            .Metadata.SetValueComparer(new ValueComparer<Dictionary<string, string>>(
                (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
                v => v.Aggregate(0, (h, kv) => HashCode.Combine(h, kv.Key.GetHashCode(), kv.Value.GetHashCode())),
                v => new Dictionary<string, string>(v)));
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.ById).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(a => a.At);
    }
}

internal sealed class AlertPolicyConfiguration : IEntityTypeConfiguration<AlertPolicy>
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public void Configure(EntityTypeBuilder<AlertPolicy> builder)
    {
        builder.ToTable("alert_policies");
        builder.Property(p => p.LargeAmounts)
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
