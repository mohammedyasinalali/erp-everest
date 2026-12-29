using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

public enum CompanyAssetKind
{
    Furniture,
    Device,
    Vehicle,
    Property,
    Software,

    /// <summary>A deposit someone gives back, such as the office rent's.</summary>
    Deposit,
    Other,
}

/// <summary>
/// Something the company owns besides cash, debts and grants (أصل, R08-01), at what it's worth now. It counts in the net
/// assets until it's sold or written off. Buying it is spending like any other, booked in the treasury.
/// </summary>
public class CompanyAsset : Entity
{
    public const int MaxNameLength = 200;
    public const int MaxNoteLength = 500;

    public CompanyAssetKind Kind { get; private set; }

    public string Name { get; private set; } = null!;

    public string? Place { get; private set; }

    /// <summary>The employee responsible for it.</summary>
    public Guid? ResponsibleId { get; private set; }

    public DateOnly PurchasedOn { get; private set; }

    public decimal Cost { get; private set; }

    /// <summary>What it's worth now (المتبقي).</summary>
    public decimal Value { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>Its reference in the old records, so an opening balance comes in once (R08-01).</summary>
    public string? LegacyRef { get; private set; }

    public string? Note { get; private set; }

    public DateOnly? RemovedOn { get; private set; }

    public string? RemoveReason { get; private set; }

    public Guid CreatedById { get; private set; }

    private CompanyAsset()
    {
    }

    public CompanyAsset(
        CompanyAssetKind kind, string? name, string? place, Guid? responsibleId, DateOnly purchasedOn, decimal cost, decimal value,
        Currency currency, string? legacyRef, string? note, Guid createdById)
    {
        LegacyRef = Text(legacyRef, Obligation.MaxLegacyRefLength, "legacyRef");
        PurchasedOn = purchasedOn;
        Cost = Amount(cost, "cost");
        Currency = currency;
        CreatedById = createdById;
        Update(kind, name, place, responsibleId, value, note);
    }

    /// <summary>What it is, who has it and what it's worth. What was paid for it doesn't change.</summary>
    public void Update(CompanyAssetKind kind, string? name, string? place, Guid? responsibleId, decimal value, string? note)
    {
        if (RemovedOn is not null)
        {
            throw new DomainException("It's no longer owned.");
        }

        if (!Enum.IsDefined(kind))
        {
            throw new DomainException("Choose what kind of thing it is.", "kind");
        }

        Kind = kind;
        Name = Text(Guard.Required(name, "The name"), MaxNameLength, "name")!;
        Place = Text(place, MaxNameLength, "place");
        ResponsibleId = responsibleId;
        Value = Amount(value, "value");
        Note = Text(note, MaxNoteLength, "note");
    }

    /// <summary>Sold, lost, written off or entered by mistake: it stops counting from that day.</summary>
    public void Remove(DateOnly on, string? reason)
    {
        if (RemovedOn is not null)
        {
            throw new DomainException("It's no longer owned.");
        }

        if (on < PurchasedOn)
        {
            throw new DomainException("It can't go before it was bought.", "on");
        }

        RemoveReason = Text(Guard.Required(reason, "The reason"), MaxNoteLength, "reason");
        RemovedOn = on;
    }

    private static decimal Amount(decimal amount, string field) => amount >= 0 && decimal.Round(amount, 2) == amount
        ? amount
        : throw new DomainException("The amount must be zero or more, with at most two decimals.", field);

    private static string? Text(string? value, int max, string field)
    {
        var text = Guard.Optional(value);
        return text?.Length > max ? throw new DomainException("The text is too long.", field) : text;
    }
}
