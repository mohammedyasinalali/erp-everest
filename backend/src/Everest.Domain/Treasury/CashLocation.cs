using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

/// <summary>Where company money sits (R07).</summary>
public enum CashLocationKind
{
    /// <summary>The office safe.</summary>
    Safe,

    /// <summary>Cash an employee holds for the company. It's the company's money, not theirs (R07-02).</summary>
    Custody,

    /// <summary>A bank account.</summary>
    Bank,

    /// <summary>Money held for someone else (e.g. a student's fees on their way to the university): never available liquidity (R07-05).</summary>
    ThirdParty,
}

/// <summary>
/// One place money is kept, in one currency, with the person responsible for it. Its balance is the opening balance
/// plus what was posted in, less what left (a transfer leaves as soon as it's sent and arrives once confirmed).
/// </summary>
public class CashLocation : Entity
{
    public const int MaxNameLength = 80;
    public const int MaxLegacyRefLength = 80;

    public string Name { get; private set; } = null!;

    public CashLocationKind Kind { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>The company account responsible for it: counts it, and confirms what is sent to it.</summary>
    public Guid HolderId { get; private set; }

    public decimal OpeningBalance { get; private set; }

    public DateOnly OpenedOn { get; private set; }

    /// <summary>The old records' reference for the opening balance, so the same balance can't be brought in twice (R08-01).</summary>
    public string? LegacyRef { get; private set; }

    public DateOnly? ClosedOn { get; private set; }

    /// <summary>Safe, custody and bank money is the company's to spend; money held for others isn't (R07-05, R08-03).</summary>
    public bool CountsAsLiquidity => Kind != CashLocationKind.ThirdParty;

    private CashLocation()
    {
    }

    public CashLocation(
        string name, CashLocationKind kind, Currency currency, Guid holderId, decimal openingBalance, DateOnly openedOn, string? legacyRef)
    {
        if (openingBalance < 0 || decimal.Round(openingBalance, 2) != openingBalance)
        {
            throw new DomainException("The opening balance must be zero or more, with at most two decimals.", "openingBalance");
        }

        Kind = kind;
        Currency = currency;
        OpeningBalance = openingBalance;
        OpenedOn = openedOn;
        LegacyRef = Guard.Optional(legacyRef);
        if (LegacyRef is { Length: > MaxLegacyRefLength })
        {
            throw new DomainException("The old reference is too long.", "legacyRef");
        }

        Update(name, holderId);
    }

    public void Update(string name, Guid holderId)
    {
        Name = Guard.Required(name, nameof(Name));
        if (Name.Length > MaxNameLength)
        {
            throw new DomainException("The name is too long.", "name");
        }

        HolderId = holderId == Guid.Empty ? throw new DomainException("Someone must be responsible for it.", "holderId") : holderId;
    }

    /// <summary>Stops using it. The caller checks it's empty and nothing is on its way to it.</summary>
    public void Close(DateOnly on)
    {
        if (ClosedOn is not null)
        {
            throw new DomainException("It's already closed.");
        }

        ClosedOn = on;
    }
}
