using Everest.Domain.Common;

namespace Everest.Domain.Grants;

/// <summary>Who bought the grant.</summary>
public enum GrantBuyer
{
    Agent,
    Student,
    Other,
}

/// <summary>How the sale is paid (نوع البيع).</summary>
public enum GrantSaleKind
{
    /// <summary>Paid on the spot: a posted receipt settles it.</summary>
    Paid,

    /// <summary>Sold on credit to an agent, against a document, even before the student is named (R06-01).</summary>
    Deferred,

    /// <summary>Set against what the company owes the agent: the agent's balance goes down and no cash comes in (R06 rule 04).</summary>
    Offset,
}

public enum GrantSaleStatus
{
    Active,
    Cancelled,
}

/// <summary>Whether the university issued the grant in the student's name (حالة الإصدار).</summary>
public enum GrantIssuance
{
    NotIssued,
    Issued,

    /// <summary>The university didn't issue it because the student wasn't admitted: apart from a student who withdrew.</summary>
    Refused,
}

/// <summary>Why a sale was cancelled (R06 rules 05 and 06).</summary>
public enum GrantSaleCancellation
{
    /// <summary>The university didn't admit the student, so the grant was never issued.</summary>
    NotAdmitted,

    /// <summary>The student withdrew.</summary>
    StudentWithdrew,

    /// <summary>Entered by mistake.</summary>
    Mistake,
}

/// <summary>
/// One sale of one grant (record SALE). The capital is frozen at the time of sale, so the result is the price less
/// that capital and the direct costs: 1900 − 1600 = 300. A sale never changes the incentive of whoever managed the agent.
/// </summary>
public class GrantSale : Entity
{
    public Guid GrantId { get; private set; }

    /// <summary>The grant it was first sold as, kept when a swap moves the sale over.</summary>
    public Guid OriginalGrantId { get; private set; }

    public GrantSaleKind Kind { get; private set; }

    public GrantBuyer Buyer { get; private set; }

    /// <summary>The agent or student, when the buyer is one.</summary>
    public Guid? BuyerId { get; private set; }

    public string BuyerName { get; private set; } = null!;

    public Guid SellerId { get; private set; }

    public decimal Price { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>The grant's capital when it was sold.</summary>
    public decimal Capital { get; private set; }

    /// <summary>What selling it cost directly.</summary>
    public decimal DirectCosts { get; private set; }

    public DateOnly SoldOn { get; private set; }

    /// <summary>The document a credit sale rests on.</summary>
    public string? DocumentRef { get; private set; }

    /// <summary>The student's application, once named. A credit sale to an agent can come before it.</summary>
    public Guid? ApplicationId { get; private set; }

    public GrantIssuance Issuance { get; private set; }

    public DateOnly? DeliveredOn { get; private set; }

    /// <summary>What the buyer owes for it: settled by a receipt, by an offset or later.</summary>
    public Guid? ObligationId { get; private set; }

    /// <summary>Whether the sale was at or under the capital, on the CEO's or the deputy's approval.</summary>
    public bool LossApproved { get; private set; }

    public Guid? LossApprovedById { get; private set; }

    public string? Note { get; private set; }

    public GrantSaleStatus Status { get; private set; }

    public GrantSaleCancellation? CancelledFor { get; private set; }

    public DateOnly? CancelledOn { get; private set; }

    public string? CancelReason { get; private set; }

    /// <summary>
    /// What goes back to the buyer of what the sale brought in, by the contract: owed in the treasury from the day it
    /// was cancelled. Nothing when nothing came in.
    /// </summary>
    public decimal? Refund { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    private GrantSale()
    {
    }

    internal GrantSale(Grant grant, GrantSaleKind kind, GrantBuyer buyer, Guid? buyerId, string? buyerName, decimal price, decimal capital,
        DateOnly on, Guid sellerId, DateTimeOffset at, string? documentRef, decimal directCosts, Guid? applicationId, string? note)
    {
        if ((buyer == GrantBuyer.Other) != (buyerId is null))
        {
            throw buyer == GrantBuyer.Other
                ? new DomainException("Enter the buyer's name only.", "buyerName")
                : new DomainException("Choose the buyer.", "buyerId");
        }

        BuyerName = Guard.Required(buyerName, "The buyer");
        if (BuyerName.Length > Grant.MaxTextLength)
        {
            throw new DomainException("The buyer's name is too long.", "buyerName");
        }

        if (kind != GrantSaleKind.Paid && buyer != GrantBuyer.Agent)
        {
            // R06-01: no reservation without payment; only an agent can buy on credit or by offset.
            throw new DomainException("Only an agent can buy on credit or against its balance. Anyone else pays on the spot.", "kind");
        }

        DocumentRef = Grant.Text(documentRef, "The document");
        if (kind == GrantSaleKind.Deferred && DocumentRef is null)
        {
            throw new DomainException("A sale on credit needs the document it rests on.", "documentRef");
        }

        _ = new Money(directCosts, grant.Currency);
        if (directCosts < 0)
        {
            throw new DomainException("Direct costs can't be negative.", "directCosts");
        }

        GrantId = grant.Id;
        OriginalGrantId = grant.Id;
        Kind = kind;
        Buyer = buyer;
        BuyerId = buyerId;
        SellerId = sellerId;
        Price = price;
        Currency = grant.Currency;
        Capital = capital;
        DirectCosts = directCosts;
        SoldOn = on;
        ApplicationId = applicationId;
        LossApproved = price <= capital;
        LossApprovedById = LossApproved ? grant.LossApprovedById : null;
        Note = Grant.Text(note, "The note", Grant.MaxNoteLength);
        Issuance = GrantIssuance.NotIssued;
        Status = GrantSaleStatus.Active;
        RecordedAt = at;
    }

    /// <summary>The disposal result: price less capital and direct costs. Negative on a loss sale.</summary>
    public decimal Result => Price - Capital - DirectCosts;

    /// <summary>Ties it to what the buyer owes for it.</summary>
    public void Owe(Guid obligationId)
    {
        if (ObligationId is not null)
        {
            throw new DomainException("The sale already has what's owed for it.");
        }

        ObligationId = obligationId;
    }

    internal void MoveTo(Grant replacement) => GrantId = replacement.Id;

    /// <summary>Names the student (a credit sale to an agent can be made before) and records the issuance (R06-03).</summary>
    public void Track(Guid? applicationId, GrantIssuance issuance, DateOnly? deliveredOn)
    {
        if (Status != GrantSaleStatus.Active)
        {
            throw new DomainException("The sale was cancelled.");
        }

        if (issuance == GrantIssuance.Issued && (applicationId ?? ApplicationId) is null)
        {
            throw new DomainException("Name the student before marking it issued.", "application");
        }

        if (deliveredOn is { } d && d < SoldOn)
        {
            throw new DomainException("It can't be delivered before it was sold.", "deliveredOn");
        }

        ApplicationId = applicationId ?? ApplicationId;
        Issuance = issuance;
        DeliveredOn = deliveredOn;
    }

    /// <summary>
    /// Cancels it (R06 rules 05 and 06): the grant goes back to stock. A refusal for non-admission is kept apart from a
    /// student who withdrew. What goes back of what it brought in (<paramref name="received"/>: cash, or another party
    /// paid for the company) follows the contract: it is said, not computed, and is never more than came in. The rest is
    /// what the company keeps.
    /// </summary>
    public void Cancel(Grant grant, GrantSaleCancellation reason, decimal received, decimal? refund, string? note, DateOnly on)
    {
        if (Status != GrantSaleStatus.Active)
        {
            throw new DomainException("The sale is already cancelled.");
        }

        if (grant.Id != GrantId)
        {
            throw new DomainException("That isn't this sale's grant.");
        }

        if (on < SoldOn)
        {
            throw new DomainException("It can't be cancelled before it was sold.");
        }

        if (received < 0 || received > Price)
        {
            throw new DomainException("That isn't what this sale brought in.");
        }

        if (received == 0)
        {
            // Set against the buyer's own balance or still unpaid: undoing that is all there is to give back.
            if (refund is not (null or 0))
            {
                throw new DomainException("Nothing came in for this sale, so there is nothing to give back.", "refund");
            }

            refund = null;
        }
        else if (refund is not { } back)
        {
            throw new DomainException("Say how much of what the sale brought in goes back: zero when the company keeps it all.", "refund");
        }
        else if (back < 0 || back > received || decimal.Round(back, 2) != back)
        {
            throw new DomainException("What goes back is between zero and what the sale brought in, with at most two decimals.", "refund");
        }

        CancelReason = Guard.Required(note, "The reason");
        if (CancelReason.Length > Grant.MaxNoteLength)
        {
            throw new DomainException("The reason is too long.");
        }

        CancelledFor = reason;
        CancelledOn = on;
        Refund = refund;
        if (reason == GrantSaleCancellation.NotAdmitted)
        {
            Issuance = GrantIssuance.Refused;
        }

        Status = GrantSaleStatus.Cancelled;
        grant.Restock();
    }
}
