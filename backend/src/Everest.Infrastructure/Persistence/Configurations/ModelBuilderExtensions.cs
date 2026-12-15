using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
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

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Stores a list as a jsonb array (enums by name), compared by its items so changes are saved.</summary>
    public static PropertyBuilder<List<T>> HasJsonList<T>(this PropertyBuilder<List<T>> property)
    {
        property.HasColumnType("jsonb")
            .HasConversion(
                v => JsonSerializer.Serialize(v, Json),
                v => JsonSerializer.Deserialize<List<T>>(v, Json) ?? new List<T>())
            .Metadata.SetValueComparer(new ValueComparer<List<T>>(
                (a, b) => a!.SequenceEqual(b!),
                v => v.Aggregate(0, (h, x) => HashCode.Combine(h, x)),
                v => v.ToList()));
        return property;
    }
}
