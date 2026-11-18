using Everest.Domain.Common;

namespace Everest.Api.Common;

public record MoneyDto(decimal Amount, Currency Currency)
{
    public static MoneyDto From(Money money) => new(money.Amount, money.Currency);
}

public record FileDto(Guid Id, string FileName, string ContentType, long SizeBytes);

internal static class MoneyTotals
{
    /// <summary>Sums per currency; never mixes currencies. Ordered by currency for stable output.</summary>
    public static List<MoneyDto> Sum(IEnumerable<Money> amounts) =>
        amounts.GroupBy(m => m.Currency)
            .OrderBy(g => g.Key)
            .Select(g => new MoneyDto(g.Sum(m => m.Amount), g.Key))
            .ToList();
}
