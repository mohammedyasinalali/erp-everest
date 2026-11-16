using Everest.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal static class ModelBuilderExtensions
{
    /// <summary>Maps a <see cref="Money"/> property to two columns: {prefix} (numeric) and {prefix}_currency (ISO code).</summary>
    public static void MapMoney<TEntity>(
        this EntityTypeBuilder<TEntity> builder,
        System.Linq.Expressions.Expression<Func<TEntity, Money?>> property,
        string prefix)
        where TEntity : class
    {
        builder.ComplexProperty(property, money =>
        {
            money.Property(m => m.Amount).HasColumnName(prefix).HasPrecision(18, 2);
            money.Property(m => m.Currency).HasColumnName($"{prefix}_currency").HasConversion<string>().HasMaxLength(3);
            money.IsRequired();
        });
    }

    public static PropertyBuilder<TEnum> HasEnumAsString<TEnum>(this PropertyBuilder<TEnum> property) =>
        property.HasConversion<string>().HasMaxLength(32);
}
