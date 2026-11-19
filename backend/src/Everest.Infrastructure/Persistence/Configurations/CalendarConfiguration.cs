using Everest.Domain.Employees;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class WorkWeekConfiguration : IEntityTypeConfiguration<WorkWeek>
{
    public void Configure(EntityTypeBuilder<WorkWeek> builder)
    {
        builder.ToTable("work_week");
        // Stored as readable text, e.g. "Saturday,Sunday".
        builder.Property(w => w.WeekendDays)
            .HasMaxLength(100)
            .HasConversion(
                v => string.Join(',', v),
                v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<DayOfWeek>).ToList())
            .Metadata.SetValueComparer(new ValueComparer<List<DayOfWeek>>(
                (a, b) => a!.SequenceEqual(b!),
                v => v.Aggregate(0, (h, d) => HashCode.Combine(h, d)),
                v => v.ToList()));
    }
}

internal sealed class PublicHolidayConfiguration : IEntityTypeConfiguration<PublicHoliday>
{
    public void Configure(EntityTypeBuilder<PublicHoliday> builder)
    {
        builder.ToTable("public_holidays", t => t.HasCheckConstraint("ck_public_holidays_dates", "ends_on >= starts_on"));
        builder.Property(h => h.Name).HasMaxLength(120);
        builder.HasIndex(h => h.StartsOn);
    }
}
