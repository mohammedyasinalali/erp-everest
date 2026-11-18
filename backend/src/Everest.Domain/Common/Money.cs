namespace Everest.Domain.Common;

/// <summary>An amount in a specific currency. Amounts in different currencies are never added together.</summary>
public sealed record Money
{
    public decimal Amount { get; private init; }

    public Currency Currency { get; private init; }

    public Money(decimal amount, Currency currency)
    {
        if (amount < 0)
        {
            throw new DomainException("Amount cannot be negative.");
        }

        if (decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("Amount cannot have more than two decimal places.");
        }

        Amount = amount;
        Currency = currency;
    }

    public override string ToString() => $"{Amount:0.00} {Currency}";
}
