using Everest.Domain.Common;

namespace Everest.Domain.Grants;

/// <summary>Where a grant came from (R06-01, نوع الاستحقاق).</summary>
public enum GrantSource
{
    /// <summary>Earned by reaching a university's target.</summary>
    Target,

    /// <summary>A partner paid a commission in grants instead of money (R05-03).</summary>
    CommissionInKind,

    /// <summary>A reward from the partner.</summary>
    Bonus,

    /// <summary>Given free. It still has its own valuation, set by the CEO.</summary>
    Free,

    /// <summary>Bought for cash, and only against a sale already agreed: never for stock.</summary>
    Purchased,
}

public enum GrantStatus
{
    /// <summary>Unsold: in stock.</summary>
    InStock,

    /// <summary>Sold: one active sale stands on it.</summary>
    Sold,

    /// <summary>Swapped for another grant, which carries on in its place (R06-03).</summary>
    Replaced,

    /// <summary>Out of stock without a sale: expired, given back to the source or written off. Its valuation is a loss.</summary>
    Withdrawn,
}

/// <summary>Why a grant left the stock without being sold.</summary>
public enum WithdrawalReason
{
    Expired,
    ReturnedToSource,
    WrittenOff,
}

/// <summary>Raised when a sale at or under the grant's capital has no prior approval from the CEO or the deputy (R06-02).</summary>
public sealed class GrantLossApprovalRequired(decimal valuation, decimal price)
    : DomainException($"Selling at {price:0.##} against a capital of {valuation:0.##} needs the prior approval of the CEO or the deputy.")
{
    public decimal Valuation { get; } = valuation;

    public decimal Price { get; } = price;
}

/// <summary>
/// One grant in stock (owner spec R06, record SCH). A grant stands apart from any student: it comes from a target, a
/// commission paid in kind, a reward, a free grant or a purchase, and has its own capital (التقييم) that only the CEO sets.
/// A commission paid in grants is valued at what was collected, so its later sale shows only the disposal result
/// (1900 − 1600 = 300), never a second commission. It is sold once; a swap stops the old grant and carries its sale and
/// capital over to the new one.
/// </summary>
public class Grant : Entity
{
    public const int MaxTextLength = 500;
    public const int MaxNoteLength = 1000;
    public const int MaxLegacyRefLength = 80;

    /// <summary>A running number for people to refer to (G-12).</summary>
    public int Number { get; private set; }

    public GrantSource Source { get; private set; }

    /// <summary>The partner the grant came from, when there is one.</summary>
    public Guid? PartnerId { get; private set; }

    /// <summary>The agreement it came under, when known (اتفاقية المصدر).</summary>
    public Guid? AgreementId { get; private set; }

    /// <summary>The agreement or letter it rests on, in words, when it isn't in the system.</summary>
    public string? SourceReference { get; private set; }

    /// <summary>The commission collection it was received as, for <see cref="GrantSource.CommissionInKind"/>.</summary>
    public Guid? CommissionCollectionId { get; private set; }

    public Guid UniversityId { get; private set; }

    /// <summary>The faculties or programmes it covers.</summary>
    public string? Faculties { get; private set; }

    /// <summary>What it doesn't cover.</summary>
    public string? Exceptions { get; private set; }

    public string? Language { get; private set; }

    /// <summary>The last day it can be used.</summary>
    public DateOnly? ValidUntil { get; private set; }

    /// <summary>How many times its agreement lets it be tried at the university; nothing means it doesn't say.</summary>
    public int? AllowedAttempts { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>Its face value: the tuition it takes off (القيمة الاسمية).</summary>
    public decimal NominalValue { get; private set; }

    /// <summary>What was paid for it in cash: only for a purchase, zero otherwise.</summary>
    public decimal CashCost { get; private set; }

    /// <summary>Its capital (التقييم / السعر المعتمد). Set by the CEO alone; a grant without one can't be sold.</summary>
    public decimal? Valuation { get; private set; }

    public Guid? ValuedById { get; private set; }

    public DateTimeOffset? ValuedAt { get; private set; }

    /// <summary>What it would sell for now, as an estimate: never part of the realised result.</summary>
    public decimal? MarketPrice { get; private set; }

    public DateOnly? MarketPriceOn { get; private set; }

    /// <summary>The lowest price the CEO or the deputy allowed in writing for a sale at or under its capital.</summary>
    public decimal? LossFloor { get; private set; }

    public Guid? LossApprovedById { get; private set; }

    public DateTimeOffset? LossApprovedAt { get; private set; }

    public string? LossNote { get; private set; }

    public DateOnly ReceivedOn { get; private set; }

    /// <summary>Its reference in the old records, so a grant of the opening stock comes in once (R08-01).</summary>
    public string? LegacyRef { get; private set; }

    public GrantStatus Status { get; private set; }

    /// <summary>The grant this one replaced, when it came from a swap.</summary>
    public Guid? ReplacesId { get; private set; }

    /// <summary>The grant that replaced this one.</summary>
    public Guid? ReplacedById { get; private set; }

    /// <summary>The face value gained (or lost) in the swap that made this grant: new face value less the old one.</summary>
    public decimal? SwapDifference { get; private set; }

    public WithdrawalReason? WithdrawnFor { get; private set; }

    public DateOnly? WithdrawnOn { get; private set; }

    public string? Note { get; private set; }

    public Guid CreatedById { get; private set; }

    private Grant()
    {
    }

    /// <summary>
    /// Enters a grant (R06-01). A purchase needs its cash cost and its source; a commission paid in kind is valued at
    /// the amount collected. Every other grant waits for the CEO's valuation before it can be sold.
    /// </summary>
    public Grant(
        int number,
        GrantSource source,
        Guid universityId,
        Currency currency,
        decimal nominalValue,
        DateOnly receivedOn,
        Guid createdById,
        Guid? partnerId = null,
        Guid? agreementId = null,
        string? sourceReference = null,
        decimal cashCost = 0,
        DateOnly? validUntil = null,
        string? faculties = null,
        string? exceptions = null,
        string? language = null,
        string? note = null,
        DateTimeOffset? at = null,
        int? allowedAttempts = null,
        string? legacyRef = null)
    {
        Number = number;
        Source = source;
        UniversityId = universityId;
        Currency = currency;
        _ = new Money(nominalValue, currency);
        if (nominalValue <= 0)
        {
            throw new DomainException("Enter the grant's face value.", "nominalValue");
        }

        NominalValue = nominalValue;
        _ = new Money(cashCost, currency);
        if (source == GrantSource.Purchased)
        {
            if (cashCost <= 0)
            {
                throw new DomainException("Enter what the grant was bought for.", "cashCost");
            }

            if (partnerId is null)
            {
                throw new DomainException("Choose who the grant is bought from.", "partnerId");
            }
        }
        else if (cashCost != 0)
        {
            throw new DomainException("Only a bought grant has a cash cost.", "cashCost");
        }

        CashCost = cashCost;
        if (source == GrantSource.Purchased)
        {
            // Bought against a sale already agreed: its capital is what it cost, so the sale shows the margin.
            Valuation = cashCost;
            ValuedById = createdById;
            ValuedAt = at;
        }

        if (validUntil is { } until && until < receivedOn)
        {
            throw new DomainException("It can't expire before it was received.", "validUntil");
        }

        PartnerId = partnerId;
        AgreementId = agreementId;
        SourceReference = Text(sourceReference, "The source reference");
        ValidUntil = validUntil;
        Faculties = Text(faculties, "The faculties");
        Exceptions = Text(exceptions, "The exceptions");
        Language = Text(language, "The language");
        Note = Text(note, "The note", MaxNoteLength);
        AllowedAttempts = Allowed(allowedAttempts);
        LegacyRef = Guard.Optional(legacyRef);
        if (LegacyRef?.Length > MaxLegacyRefLength)
        {
            throw new DomainException("The old reference is too long.", "legacyRef");
        }

        ReceivedOn = receivedOn;
        CreatedById = createdById;
        Status = GrantStatus.InStock;
    }

    /// <summary>
    /// Whether a grant entered into stock belongs to the opening stock (R08-01): it was received before the day the
    /// books opened, or the books haven't opened yet, so everything on hand is from the old records. A bought grant
    /// never is: it is bought against a sale already agreed, never for stock.
    /// </summary>
    public static bool IsOpeningStock(GrantSource source, DateOnly receivedOn, DateOnly? booksOpenedOn) =>
        source != GrantSource.Purchased && (booksOpenedOn is not { } opened || receivedOn < opened);

    /// <summary>A grant a partner paid a commission with: its capital is the amount collected, so selling it never counts the commission again.</summary>
    public static Grant FromCommission(int number, Guid collectionId, Guid partnerId, Guid? agreementId, Guid universityId, Currency currency,
        decimal collected, decimal nominalValue, DateOnly receivedOn, Guid byId, DateTimeOffset at, DateOnly? validUntil = null, string? note = null)
    {
        var grant = new Grant(number, GrantSource.CommissionInKind, universityId, currency, nominalValue, receivedOn, byId, partnerId, agreementId,
            validUntil: validUntil, note: note)
        {
            CommissionCollectionId = collectionId,
        };
        grant.SetValuation(collected, byId, at);
        return grant;
    }

    public bool IsExpired(DateOnly today) => ValidUntil is { } until && until < today;

    /// <summary>Days in stock, as of <paramref name="today"/> (R06-05).</summary>
    public int AgeDays(DateOnly today) => today.DayNumber - ReceivedOn.DayNumber;

    /// <summary>Market price less capital: what selling now would be expected to give. An estimate, never realised (R06-05).</summary>
    public decimal? ExpectedDifference => MarketPrice is { } market && Valuation is { } capital ? market - capital : null;

    /// <summary>
    /// Sets its capital (R06-02: the CEO alone). Only while it's in stock, and never for a commission paid in kind,
    /// whose capital is what was collected.
    /// </summary>
    public void Value(decimal valuation, Guid byId, DateTimeOffset at)
    {
        if (Status != GrantStatus.InStock)
        {
            throw new DomainException("Only a grant in stock can be valued.");
        }

        if (Source == GrantSource.CommissionInKind)
        {
            throw new DomainException("A grant received as commission is valued at what was collected.");
        }

        if (Source == GrantSource.Purchased)
        {
            throw new DomainException("A bought grant is valued at what it cost.");
        }

        SetValuation(valuation, byId, at);
        // An approval was given against the old capital.
        ClearLossApproval();
    }

    private void SetValuation(decimal valuation, Guid byId, DateTimeOffset at)
    {
        _ = new Money(valuation, Currency);
        if (valuation <= 0)
        {
            throw new DomainException("Enter the grant's capital.", "valuation");
        }

        Valuation = valuation;
        ValuedById = byId;
        ValuedAt = at;
    }

    public void SetMarketPrice(decimal? price, DateOnly on)
    {
        if (price is { } p)
        {
            _ = new Money(p, Currency);
            if (p <= 0)
            {
                throw new DomainException("Enter the market price, or clear it.", "price");
            }
        }

        MarketPrice = price;
        MarketPriceOn = price is null ? null : on;
    }

    /// <summary>
    /// Corrects where the grant came from, what it covers and when it ends (R06-03). The capital isn't touched here. Who a
    /// bought grant came from, or one received as commission, is settled by the money.
    /// </summary>
    public void UpdateTerms(Guid? partnerId, Guid? agreementId, string? faculties, string? exceptions, string? language, DateOnly? validUntil,
        int? allowedAttempts, string? sourceReference, string? note)
    {
        if (Status is GrantStatus.Replaced or GrantStatus.Withdrawn)
        {
            throw new DomainException("This grant is closed.");
        }

        if (validUntil is { } until && until < ReceivedOn)
        {
            throw new DomainException("It can't expire before it was received.", "validUntil");
        }

        if (Source is GrantSource.Purchased or GrantSource.CommissionInKind && partnerId != PartnerId)
        {
            throw new DomainException("Who it came from can't change: the money was settled with them.", "partnerId");
        }

        PartnerId = partnerId;
        AgreementId = agreementId;
        AllowedAttempts = Allowed(allowedAttempts);
        Faculties = Text(faculties, "The faculties");
        Exceptions = Text(exceptions, "The exceptions");
        Language = Text(language, "The language");
        SourceReference = Text(sourceReference, "The source reference");
        Note = Text(note, "The note", MaxNoteLength);
        ValidUntil = validUntil;
    }

    /// <summary>
    /// The CEO or the deputy allows, in writing and ahead of the sale, selling at or under the capital down to
    /// <paramref name="floor"/> (R06-02).
    /// </summary>
    public void ApproveLoss(decimal floor, string? note, Guid byId, DateTimeOffset at)
    {
        if (Status != GrantStatus.InStock)
        {
            throw new DomainException("Only a grant in stock can be sold.");
        }

        if (Valuation is not { } capital)
        {
            throw new DomainException("The grant has no capital yet.");
        }

        _ = new Money(floor, Currency);
        if (floor <= 0)
        {
            throw new DomainException("Enter the lowest price allowed.", "floor");
        }

        if (floor > capital)
        {
            throw new DomainException("A price above the capital needs no approval.", "floor");
        }

        LossFloor = floor;
        LossNote = Guard.Required(note, "The written approval");
        if (LossNote.Length > MaxNoteLength)
        {
            throw new DomainException("The approval is too long.");
        }

        LossApprovedById = byId;
        LossApprovedAt = at;
    }

    private void ClearLossApproval()
    {
        LossFloor = null;
        LossApprovedById = null;
        LossApprovedAt = null;
        LossNote = null;
    }

    /// <summary>
    /// Sells it (R06-02, R06-03). It must be in stock, valued and still valid. A price at or under the capital needs
    /// the prior approval down to that price. A grant is sold once.
    /// </summary>
    public GrantSale Sell(GrantSaleKind kind, GrantBuyer buyer, Guid? buyerId, string? buyerName, decimal price, DateOnly on, Guid sellerId,
        DateTimeOffset at, string? documentRef = null, decimal directCosts = 0, Guid? applicationId = null, string? note = null)
    {
        if (Status != GrantStatus.InStock)
        {
            throw new DomainException(Status == GrantStatus.Sold ? "This grant is already sold." : "This grant isn't in stock.");
        }

        if (Valuation is not { } capital)
        {
            throw new DomainException("The CEO hasn't set the grant's capital yet.");
        }

        if (IsExpired(on))
        {
            throw new DomainException("The grant has expired.", "soldOn");
        }

        _ = new Money(price, Currency);
        if (price <= 0)
        {
            throw new DomainException("Enter the sale price.", "price");
        }

        if (price <= capital && (LossFloor is not { } floor || price < floor))
        {
            throw new GrantLossApprovalRequired(capital, price);
        }

        var sale = new GrantSale(this, kind, buyer, buyerId, buyerName, price, capital, on, sellerId, at, documentRef, directCosts, applicationId, note);
        Status = GrantStatus.Sold;
        return sale;
    }

    /// <summary>
    /// Tries it for a student at the university (R06-03), once sold: trying an unsold grant would reserve it for free.
    /// One attempt waits at a time, none follows one that was accepted, and there are no more than the agreement allows.
    /// </summary>
    public GrantAttempt Attempt(GrantSale sale, IReadOnlyCollection<GrantAttempt> before, Guid applicationId, DateOnly on, string? note, Guid byId, DateTimeOffset at)
    {
        if (Status != GrantStatus.Sold || sale.GrantId != Id || sale.Status != GrantSaleStatus.Active)
        {
            throw new DomainException("Only a sold grant is used for a student.");
        }

        if (sale.Issuance == GrantIssuance.Issued)
        {
            throw new DomainException("The university already issued this grant.");
        }

        if (before.Any(a => a.Outcome == GrantAttemptOutcome.Waiting))
        {
            throw new DomainException("An attempt still waits for the university's answer.");
        }

        if (AllowedAttempts is { } allowed && Used(before) >= allowed)
        {
            throw new DomainException("The agreement allows no more attempts.");
        }

        if (on < sale.SoldOn)
        {
            throw new DomainException("It can't be tried before it was sold.", "on");
        }

        if (IsExpired(on))
        {
            throw new DomainException("The grant has expired.", "on");
        }

        return new GrantAttempt(Id, sale.Id, applicationId, on, note, byId, at);
    }

    /// <summary>The attempts that count against what the agreement allows: a dropped one had no answer.</summary>
    public static int Used(IEnumerable<GrantAttempt> attempts) => attempts.Count(a => a.Outcome != GrantAttemptOutcome.Dropped);

    /// <summary>A cancelled sale gives the grant back to the stock, unless it was swapped meanwhile.</summary>
    internal void Restock()
    {
        if (Status == GrantStatus.Sold)
        {
            Status = GrantStatus.InStock;
        }
    }

    /// <summary>
    /// Swaps it for a new grant (R06-03): this one stops, the new one takes its source, capital and origin, carries
    /// its sale over and records the face value difference. Nothing is collected or sold a second time.
    /// </summary>
    public Grant SwapFor(int number, Guid universityId, decimal nominalValue, DateOnly on, Guid byId, GrantSale? activeSale,
        DateOnly? validUntil = null, string? faculties = null, string? exceptions = null, string? language = null, string? note = null,
        int? allowedAttempts = null)
    {
        if (Status is not (GrantStatus.InStock or GrantStatus.Sold))
        {
            throw new DomainException("This grant is closed.");
        }

        if (Status == GrantStatus.Sold && (activeSale is null || activeSale.GrantId != Id || activeSale.Status != GrantSaleStatus.Active))
        {
            throw new DomainException("The grant's sale is needed to carry it over.");
        }

        if (on < ReceivedOn)
        {
            throw new DomainException("It can't be swapped before it was received.", "on");
        }

        var replacement = new Grant(number, GrantSource.Free, universityId, Currency, nominalValue, on, byId, PartnerId, AgreementId,
            SourceReference, 0, validUntil, faculties, exceptions, language, note, allowedAttempts: allowedAttempts)
        {
            Source = Source,
            CommissionCollectionId = CommissionCollectionId,
            Valuation = Valuation,
            ValuedById = ValuedById,
            ValuedAt = ValuedAt,
            MarketPrice = MarketPrice,
            MarketPriceOn = MarketPriceOn,
            ReplacesId = Id,
            SwapDifference = nominalValue - NominalValue,
        };

        if (Status == GrantStatus.Sold)
        {
            activeSale!.MoveTo(replacement);
            replacement.Status = GrantStatus.Sold;
        }

        ReplacedById = replacement.Id;
        Status = GrantStatus.Replaced;
        return replacement;
    }

    /// <summary>Takes it out of stock without a sale (R06-05): expired, given back or written off. Its capital becomes a loss.</summary>
    public void Withdraw(WithdrawalReason reason, DateOnly on, string? note)
    {
        if (Status != GrantStatus.InStock)
        {
            throw new DomainException("Only a grant in stock can be taken out.");
        }

        if (on < ReceivedOn)
        {
            throw new DomainException("It can't leave before it was received.", "on");
        }

        WithdrawnFor = reason;
        WithdrawnOn = on;
        Note = Text(note, "The note", MaxNoteLength) ?? Note;
        Status = GrantStatus.Withdrawn;
    }

    private static int? Allowed(int? attempts) => attempts is null or (> 0 and <= 100)
        ? attempts
        : throw new DomainException("The attempts allowed are a number above zero, or empty.", "allowedAttempts");

    internal static string? Text(string? value, string name, int max = MaxTextLength)
    {
        var text = Guard.Optional(value);
        if (text is { Length: var length } && length > max)
        {
            throw new DomainException($"{name} is too long.");
        }

        return text;
    }
}
