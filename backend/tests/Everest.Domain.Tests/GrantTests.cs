using Everest.Domain.Common;
using Everest.Domain.Grants;

namespace Everest.Domain.Tests;

/// <summary>Grant stock and the result of selling it (owner spec R06).</summary>
public class GrantTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private static readonly DateTimeOffset At = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Ceo = Guid.NewGuid();
    private static readonly Guid Seller = Guid.NewGuid();
    private static readonly Guid University = Guid.NewGuid();
    private static readonly Guid Agent = Guid.NewGuid();

    private static Grant Valued(decimal capital = 1600, GrantSource source = GrantSource.Target, DateOnly? validUntil = null)
    {
        var grant = new Grant(1, source, University, Currency.USD, 4000, Day, Ceo, validUntil: validUntil);
        grant.Value(capital, Ceo, At);
        return grant;
    }

    private static GrantSale SellToAgent(Grant grant, decimal price, GrantSaleKind kind = GrantSaleKind.Paid) =>
        grant.Sell(kind, GrantBuyer.Agent, Agent, "Agent", price, Day, Seller, At, kind == GrantSaleKind.Deferred ? "Letter 7" : null);

    [Fact]
    public void A_sold_grant_is_tried_as_often_as_its_agreement_allows_and_accepted_it_is_issued()
    {
        var grant = new Grant(1, GrantSource.Target, University, Currency.USD, 4000, Day, Ceo, allowedAttempts: 2);
        grant.Value(1600, Ceo, At);
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var tried = new List<GrantAttempt>();
        GrantAttempt Try(GrantSale s, Guid application) => grant.Attempt(s, tried, application, Day, null, Ceo, At);
        var sale = SellToAgent(grant, 1900);

        tried.Add(Try(sale, first));
        // The first still waits.
        Assert.Throws<DomainException>(() => Try(sale, second));
        Assert.Equal("note", Assert.Throws<DomainException>(() => tried[0].Answer(false, sale, Day, " ")).Field);
        tried[0].Answer(false, sale, Day.AddDays(3), "Not admitted");
        Assert.Equal(GrantIssuance.NotIssued, sale.Issuance);

        tried.Add(Try(sale, second));
        tried[1].Drop(Day);
        Assert.Equal(1, Grant.Used(tried));
        tried.Add(Try(sale, second));
        tried[2].Answer(true, sale, Day.AddDays(5), null);
        Assert.Equal((GrantIssuance.Issued, (Guid?)second), (sale.Issuance, sale.ApplicationId));
        Assert.Throws<DomainException>(() => Try(sale, first));

        // The student withdrew and it's sold again: the agreement still allows only two.
        sale.Cancel(grant, GrantSaleCancellation.StudentWithdrew, 1900, 1900, "Withdrew", Day);
        Assert.Throws<DomainException>(() => Try(sale, first));
        Assert.Throws<DomainException>(() => Try(SellToAgent(grant, 1900), first));
    }

    [Fact]
    public void Selling_above_the_capital_gives_only_the_difference()
    {
        // R06-04: valued at 1600, sold at 1900, the grant result rises by 300 only.
        var grant = Valued();
        var sale = SellToAgent(grant, 1900);
        Assert.Equal(300m, sale.Result);
        Assert.Equal(GrantStatus.Sold, grant.Status);
        Assert.False(sale.LossApproved);
    }

    [Fact]
    public void Selling_under_the_capital_needs_prior_approval()
    {
        // R06-02: valued at 1600, sold at 1500 needs approval and shows −100.
        var grant = Valued();
        var refused = Assert.Throws<GrantLossApprovalRequired>(() => SellToAgent(grant, 1500));
        Assert.Equal((1600m, 1500m), (refused.Valuation, refused.Price));
        Assert.Equal(GrantStatus.InStock, grant.Status);

        grant.ApproveLoss(1500, "Ali, by email", Ceo, At);
        var sale = SellToAgent(grant, 1500, GrantSaleKind.Offset);
        Assert.Equal(-100m, sale.Result);
        Assert.True(sale.LossApproved);
        Assert.Equal(Ceo, sale.LossApprovedById);
    }

    [Fact]
    public void Selling_at_the_capital_also_needs_approval_and_not_under_its_floor()
    {
        var grant = Valued();
        Assert.Throws<GrantLossApprovalRequired>(() => SellToAgent(grant, 1600));
        grant.ApproveLoss(1550, "Deputy", Ceo, At);
        Assert.Throws<GrantLossApprovalRequired>(() => SellToAgent(grant, 1549));
        Assert.Equal(0m, SellToAgent(grant, 1600).Result);
    }

    [Fact]
    public void A_new_capital_drops_the_old_approval()
    {
        var grant = Valued();
        grant.ApproveLoss(1500, "Ali", Ceo, At);
        grant.Value(1700, Ceo, At);
        Assert.Null(grant.LossFloor);
        Assert.Throws<GrantLossApprovalRequired>(() => SellToAgent(grant, 1500));
    }

    [Fact]
    public void A_grant_is_sold_once()
    {
        var grant = Valued();
        SellToAgent(grant, 1900);
        var ex = Assert.Throws<DomainException>(() => SellToAgent(grant, 2000));
        Assert.Contains("already sold", ex.Message);
    }

    [Fact]
    public void A_grant_without_capital_or_expired_is_not_sold()
    {
        var unvalued = new Grant(1, GrantSource.Free, University, Currency.USD, 3000, Day, Ceo);
        Assert.Throws<DomainException>(() => SellToAgent(unvalued, 900));

        var expired = Valued(validUntil: Day);
        Assert.Throws<DomainException>(() => expired.Sell(GrantSaleKind.Paid, GrantBuyer.Agent, Agent, "Agent", 1900, Day.AddDays(1), Seller, At));
    }

    [Fact]
    public void No_reservation_without_payment_except_a_documented_credit_sale_to_an_agent()
    {
        // R06-01: a student or anyone else pays on the spot; an agent can buy on credit against a document.
        var grant = Valued();
        Assert.Throws<DomainException>(() =>
            grant.Sell(GrantSaleKind.Deferred, GrantBuyer.Student, Guid.NewGuid(), "Student", 1900, Day, Seller, At, "Letter"));
        Assert.Throws<DomainException>(() =>
            grant.Sell(GrantSaleKind.Deferred, GrantBuyer.Agent, Agent, "Agent", 1900, Day, Seller, At));
        Assert.Equal(GrantStatus.InStock, grant.Status);

        // Before the student is named.
        var sale = SellToAgent(grant, 1900, GrantSaleKind.Deferred);
        Assert.Null(sale.ApplicationId);
        Assert.Throws<DomainException>(() => sale.Track(null, GrantIssuance.Issued, null));
        var application = Guid.NewGuid();
        sale.Track(application, GrantIssuance.Issued, Day.AddDays(3));
        Assert.Equal((application, GrantIssuance.Issued), (sale.ApplicationId, sale.Issuance));
    }

    [Fact]
    public void Opening_stock_is_what_came_before_the_books_opened_and_carries_its_old_reference()
    {
        var opened = new DateOnly(2026, 11, 16);
        // R08-01: received before the books opened, or entered while they haven't opened at all.
        Assert.True(Grant.IsOpeningStock(GrantSource.Target, opened.AddDays(-1), opened));
        Assert.True(Grant.IsOpeningStock(GrantSource.Free, Day, null));
        Assert.False(Grant.IsOpeningStock(GrantSource.Bonus, opened, opened));
        // A bought grant comes with its sale: it is never stock from the old records.
        Assert.False(Grant.IsOpeningStock(GrantSource.Purchased, opened.AddDays(-1), opened));
        Assert.False(Grant.IsOpeningStock(GrantSource.Purchased, Day, null));

        var grant = new Grant(1, GrantSource.Target, University, Currency.USD, 4000, Day, Ceo, legacyRef: "  OLD-17 ");
        Assert.Equal("OLD-17", grant.LegacyRef);
        Assert.Null(new Grant(1, GrantSource.Target, University, Currency.USD, 4000, Day, Ceo, legacyRef: "  ").LegacyRef);
        Assert.Equal("legacyRef", Assert.Throws<DomainException>(() =>
            new Grant(1, GrantSource.Target, University, Currency.USD, 4000, Day, Ceo, legacyRef: new string('9', Grant.MaxLegacyRefLength + 1))).Field);

        // The grant it is swapped for is a new one: the reference stays with the one that came in.
        grant.Value(1600, Ceo, At);
        var replacement = grant.SwapFor(2, University, 4000, Day, Ceo, null);
        Assert.Equal(("OLD-17", null), (grant.LegacyRef, replacement.LegacyRef));
    }

    [Fact]
    public void A_purchase_needs_its_cost_and_who_it_is_bought_from_and_only_a_purchase_has_a_cost()
    {
        Assert.Throws<DomainException>(() => new Grant(1, GrantSource.Purchased, University, Currency.USD, 4000, Day, Ceo, Guid.NewGuid()));
        Assert.Throws<DomainException>(() => new Grant(1, GrantSource.Purchased, University, Currency.USD, 4000, Day, Ceo, cashCost: 1000));
        Assert.Throws<DomainException>(() => new Grant(1, GrantSource.Target, University, Currency.USD, 4000, Day, Ceo, cashCost: 1000));
        var bought = new Grant(1, GrantSource.Purchased, University, Currency.USD, 4000, Day, Ceo, Guid.NewGuid(), cashCost: 1000);
        Assert.Equal((1000m, 1000m), (bought.CashCost, bought.Valuation!.Value));
        Assert.Throws<DomainException>(() => bought.Value(1200, Ceo, At));
    }

    [Fact]
    public void A_commission_paid_in_grants_is_valued_at_what_was_collected_and_never_revalued()
    {
        // R05-03: 700 collected as a grant. Sold later at 900, the difference is 200 before its costs.
        var grant = Grant.FromCommission(1, Guid.NewGuid(), Guid.NewGuid(), null, University, Currency.USD, 700, 2500, Day, Ceo, At);
        Assert.Equal(700m, grant.Valuation);
        Assert.Throws<DomainException>(() => grant.Value(900, Ceo, At));
        var sale = grant.Sell(GrantSaleKind.Paid, GrantBuyer.Other, null, "Someone", 900, Day, Seller, At, directCosts: 50);
        Assert.Equal(150m, sale.Result);
    }

    [Fact]
    public void A_swap_stops_the_old_grant_and_carries_its_sale_capital_and_origin()
    {
        // R06-03: the swap stops the old grant and links the new one to it; nothing is sold twice.
        var collection = Guid.NewGuid();
        var old = Grant.FromCommission(1, collection, Guid.NewGuid(), null, University, Currency.USD, 1600, 4000, Day, Ceo, At);
        var sale = SellToAgent(old, 1900);
        var replacement = old.SwapFor(2, University, 4500, Day.AddDays(2), Ceo, sale);

        Assert.Equal((GrantStatus.Replaced, replacement.Id), (old.Status, old.ReplacedById));
        Assert.Equal((GrantStatus.Sold, old.Id, 1600m), (replacement.Status, replacement.ReplacesId, replacement.Valuation!.Value));
        Assert.Equal((GrantSource.CommissionInKind, collection), (replacement.Source, replacement.CommissionCollectionId));
        Assert.Equal(500m, replacement.SwapDifference);
        Assert.Equal((replacement.Id, old.Id), (sale.GrantId, sale.OriginalGrantId));
        Assert.Throws<DomainException>(() => SellToAgent(replacement, 2000));
        Assert.Throws<DomainException>(() => old.SwapFor(3, University, 4000, Day, Ceo, sale));
    }

    [Fact]
    public void A_swap_of_a_sold_grant_needs_its_sale()
    {
        var grant = Valued();
        SellToAgent(grant, 1900);
        Assert.Throws<DomainException>(() => grant.SwapFor(2, University, 4000, Day, Ceo, null));
    }

    [Fact]
    public void A_cancelled_sale_gives_the_grant_back_and_keeps_non_admission_apart()
    {
        var grant = Valued();
        var sale = SellToAgent(grant, 1900);
        string? Refused(decimal received, decimal? refund) => Assert.Throws<DomainException>(() =>
            sale.Cancel(grant, GrantSaleCancellation.StudentWithdrew, received, refund, "Withdrew", Day)).Field;

        // What goes back is said whenever something came in, and is never more than came in.
        Assert.Equal("refund", Refused(1900, null));
        Assert.Equal("refund", Refused(500, 600));
        Assert.Equal("refund", Refused(1900, 100.555m));
        // The sale can't have brought in more than its price.
        Assert.Null(Refused(2000, 0));
        Assert.Equal(GrantStatus.Sold, grant.Status);

        sale.Cancel(grant, GrantSaleCancellation.NotAdmitted, 1900, 1500, "Not admitted", Day.AddDays(5));
        Assert.Equal((GrantSaleStatus.Cancelled, GrantIssuance.Refused, 1500m), (sale.Status, sale.Issuance, sale.Refund!.Value));
        Assert.Equal(GrantStatus.InStock, grant.Status);
        Assert.Throws<DomainException>(() => sale.Cancel(grant, GrantSaleCancellation.Mistake, 1900, 1900, "Again", Day.AddDays(5)));

        // The grant can be sold again.
        var again = SellToAgent(grant, 2000, GrantSaleKind.Offset);
        Assert.Equal(400m, again.Result);
        Assert.Equal(GrantStatus.Sold, grant.Status);

        // Set against the agent's balance, it brought in nothing: there is nothing to give back.
        Assert.Equal("refund", Assert.Throws<DomainException>(() =>
            again.Cancel(grant, GrantSaleCancellation.Mistake, 0, 100, "Wrong agent", Day.AddDays(6))).Field);
        again.Cancel(grant, GrantSaleCancellation.Mistake, 0, null, "Wrong agent", Day.AddDays(6));
        Assert.Null(again.Refund);
        Assert.Equal(GrantStatus.InStock, grant.Status);
    }

    [Fact]
    public void A_withdrawn_grant_leaves_the_stock()
    {
        var grant = Valued();
        grant.Withdraw(WithdrawalReason.Expired, Day.AddDays(30), "Ran out");
        Assert.Equal((GrantStatus.Withdrawn, WithdrawalReason.Expired), (grant.Status, grant.WithdrawnFor!.Value));
        Assert.Throws<DomainException>(() => SellToAgent(grant, 1900));
        Assert.Throws<DomainException>(() => grant.Withdraw(WithdrawalReason.WrittenOff, Day.AddDays(31), null));
    }

    [Fact]
    public void The_market_price_is_an_estimate_beside_the_capital()
    {
        // R06-05: an unsold grant shows the expected market difference, outside realised profit.
        var grant = Valued();
        Assert.Null(grant.ExpectedDifference);
        grant.SetMarketPrice(1750, Day);
        Assert.Equal(150m, grant.ExpectedDifference);
        Assert.Equal(10, grant.AgeDays(Day.AddDays(10)));
        grant.SetMarketPrice(null, Day);
        Assert.Null(grant.MarketPriceOn);
    }
}
