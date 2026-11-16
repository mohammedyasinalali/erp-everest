using Everest.Domain.Common;

namespace Everest.Domain.Tests;

public class MoneyTests
{
    [Fact]
    public void Rejects_negative_amounts() =>
        Assert.Throws<DomainException>(() => new Money(-1, Currency.USD));

    [Fact]
    public void Rejects_more_than_two_decimals() =>
        Assert.Throws<DomainException>(() => new Money(10.001m, Currency.TRY));

    [Fact]
    public void Equal_when_amount_and_currency_match()
    {
        Assert.Equal(new Money(1600, Currency.USD), new Money(1600.00m, Currency.USD));
        Assert.NotEqual(new Money(1600, Currency.USD), new Money(1600, Currency.EUR));
    }
}
