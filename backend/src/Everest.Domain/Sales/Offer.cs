using Everest.Domain.Common;

namespace Everest.Domain.Sales;

public enum OfferStatus
{
    /// <summary>Within the limits: no approval needed.</summary>
    Approved,

    /// <summary>Below the minimum, with cashback or an exception: waits for the sales manager (R02-02).</summary>
    PendingApproval,

    Rejected,
}

/// <summary>
/// The price offered to an inquiry (R02-02). The base and the minimum come from the program; the first price offered
/// is never overwritten. Going below the minimum, giving cashback or making an exception waits for the sales manager,
/// and nobody approves their own offer.
/// </summary>
public class Offer : Entity
{
    public Guid LeadId { get; private set; }

    public Lead Lead { get; private set; } = null!;

    public Guid? ProgramId { get; private set; }

    /// <summary>The application it was for, once the student applies: its cashback counts against the agent's share (R05-02).</summary>
    public Guid? ApplicationId { get; private set; }

    public Currency Currency { get; private set; }

    public decimal BasePrice { get; private set; }

    public decimal MinimumPrice { get; private set; }

    public decimal FirstPrice { get; private set; }

    public DateTimeOffset FirstOfferedAt { get; private set; }

    public decimal FinalPrice { get; private set; }

    public decimal Cashback { get; private set; }

    public DateOnly? ValidUntil { get; private set; }

    public string? Exception { get; private set; }

    public OfferStatus Status { get; private set; }

    public Guid OfferedById { get; private set; }

    public DateTimeOffset OfferedAt { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    public decimal Discount => BasePrice - FinalPrice;

    public bool NeedsApproval => FinalPrice < MinimumPrice || Cashback > 0 || Exception is not null;

    /// <summary>The day it was good until has passed. A rejected offer has nothing left to expire.</summary>
    public bool IsPast(DateOnly today) => ValidUntil < today && Status != OfferStatus.Rejected;

    private Offer()
    {
    }

    internal Offer(Lead lead, Money basePrice, decimal minimum, decimal price, decimal cashback, DateOnly? validUntil, string? exception, Guid byUserId, DateTimeOffset at)
    {
        Lead = lead;
        LeadId = lead.Id;
        Set(basePrice, minimum, price, cashback, validUntil, exception, byUserId, at);
        FirstPrice = FinalPrice;
        FirstOfferedAt = at;
    }

    public void ForProgram(Guid? programId) => ProgramId = programId;

    public void ForApplication(Guid? applicationId) => ApplicationId = applicationId;

    internal void Revise(Money basePrice, decimal minimum, decimal price, decimal cashback, DateOnly? validUntil, string? exception, Guid byUserId, DateTimeOffset at)
    {
        if (basePrice.Currency != Currency)
        {
            throw new DomainException($"The offer is in {Currency}: keep the same currency.", "programId");
        }

        Set(basePrice, minimum, price, cashback, validUntil, exception, byUserId, at);
    }

    public void Approve(Guid byUserId, DateTimeOffset at, string? note)
    {
        Decide(byUserId);
        Status = OfferStatus.Approved;
        DecidedById = byUserId;
        DecidedAt = at;
        DecisionNote = Guard.Optional(note);
    }

    public void Reject(Guid byUserId, DateTimeOffset at, string note)
    {
        Decide(byUserId);
        var reason = Guard.Required(note, nameof(DecisionNote));
        Status = OfferStatus.Rejected;
        DecidedById = byUserId;
        DecidedAt = at;
        DecisionNote = reason;
    }

    private void Decide(Guid byUserId)
    {
        if (Status != OfferStatus.PendingApproval)
        {
            throw new DomainException("This offer isn't waiting for approval.");
        }

        if (byUserId == OfferedById)
        {
            throw new DomainException("Someone else approves the offer you made.");
        }
    }

    private void Set(Money basePrice, decimal minimum, decimal price, decimal cashback, DateOnly? validUntil, string? exception, Guid byUserId, DateTimeOffset at)
    {
        _ = new Money(price, basePrice.Currency);
        _ = new Money(cashback, basePrice.Currency);
        if (price <= 0)
        {
            throw new DomainException("Enter the price offered.", "price");
        }

        if (price > basePrice.Amount)
        {
            throw new DomainException("The price offered can't be above the base price.", "price");
        }

        if (cashback >= price)
        {
            throw new DomainException("The cashback must be less than the price.", "cashback");
        }

        Currency = basePrice.Currency;
        BasePrice = basePrice.Amount;
        MinimumPrice = Math.Min(minimum, basePrice.Amount);
        FinalPrice = price;
        Cashback = cashback;
        ValidUntil = validUntil;
        Exception = Guard.Optional(exception);
        OfferedById = byUserId;
        OfferedAt = at;
        DecidedById = null;
        DecidedAt = null;
        DecisionNote = null;
        Status = NeedsApproval ? OfferStatus.PendingApproval : OfferStatus.Approved;
    }
}
