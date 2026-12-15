using Everest.Domain.Common;
using Everest.Domain.Sales;
using Everest.Domain.Students;

namespace Everest.Domain.Tests;

public class SalesTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 16, 10, 0, 0, TimeSpan.FromHours(3));

    [Fact]
    public void Broadcast_and_referral_inquiries_count_only_when_linked()
    {
        var me = Guid.NewGuid();
        var broadcast = new Lead("زائر", "+90 1", LeadSource.Broadcast, me, me);
        Assert.False(broadcast.IsAttributed);
        broadcast.Update("زائر", "+90 1", LeadSource.Broadcast, null, null, "LIVE-1", "ignored", null);
        Assert.Equal(("LIVE-1", (string?)null), (broadcast.BroadcastRef, broadcast.ReferrerName));
        Assert.True(broadcast.IsAttributed);

        var referral = new Lead("سارة", "+90 2", LeadSource.Referral, me, me);
        Assert.False(referral.IsAttributed);
        Assert.True(new Lead("ليلى", "+90 3", LeadSource.WalkIn, me, me).IsAttributed);
    }

    [Fact]
    public void Converting_closes_the_inquiry_and_keeps_where_it_came_from()
    {
        var me = Guid.NewGuid();
        var lead = new Lead("سارة", "+90 2", LeadSource.Referral, me, me);
        lead.Update("سارة", "+90 2", LeadSource.Referral, "طب", new DateOnly(2026, 11, 20), null, "أبو سامر", null);
        lead.AddNote("حكينا", new DateOnly(2026, 11, 25), me, At);
        Assert.Equal(LeadStatus.Contacted, lead.Status);

        lead.ConvertTo(new Student("سارة"), At);
        Assert.Equal((LeadStatus.Converted, (DateOnly?)null, "أبو سامر"), (lead.Status, lead.FollowUpOn, lead.ReferrerName));
        Assert.Throws<DomainException>(() => lead.AddNote("x", null, me, At));
        Assert.Throws<DomainException>(() => lead.MarkLost("x"));
    }

    [Fact]
    public void The_first_offer_is_kept_and_going_below_the_minimum_needs_someone_else()
    {
        var consultant = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var lead = new Lead("عمر", "+90 1", LeadSource.Website, consultant, consultant);
        var basePrice = new Money(10000, Currency.USD);

        var offer = lead.MakeOffer(basePrice, 9000, 9500, 0, null, null, consultant, At);
        Assert.Equal((OfferStatus.Approved, 9500m, LeadStatus.Negotiating), (offer.Status, offer.FirstPrice, lead.Status));

        lead.MakeOffer(basePrice, 9000, 8500, 0, null, null, consultant, At.AddDays(2));
        Assert.Equal((OfferStatus.PendingApproval, 9500m, 8500m, 1500m), (offer.Status, offer.FirstPrice, offer.FinalPrice, offer.Discount));
        Assert.Throws<DomainException>(() => offer.Approve(consultant, At, null));
        Assert.Throws<DomainException>(() => offer.Reject(manager, At, " "));
        offer.Approve(manager, At, null);
        Assert.Equal(OfferStatus.Approved, offer.Status);

        Assert.Throws<DomainException>(() => lead.MakeOffer(new Money(10000, Currency.EUR), 9000, 9500, 0, null, null, consultant, At));
        Assert.Throws<DomainException>(() => lead.MakeOffer(basePrice, 9000, 9500, 9500, null, null, consultant, At));
        Assert.Equal(OfferStatus.PendingApproval, lead.MakeOffer(basePrice, 9000, 9500, 100, null, null, consultant, At).Status);
    }
}
