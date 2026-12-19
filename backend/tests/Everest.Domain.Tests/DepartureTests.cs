using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Tasks;

namespace Everest.Domain.Tests;

/// <summary>R09-04: what an employee holds, and the management's decision on their account when they leave.</summary>
public class DepartureTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 18);
    private static readonly Guid Hr = Guid.NewGuid();
    private static readonly Guid Ceo = Guid.NewGuid();

    private static Departure Open() => new(Guid.NewGuid(), Today.AddDays(10), " استقالة ", Hr, Now);

    [Fact]
    public void Nothing_changes_for_the_account_until_the_management_decides()
    {
        var departure = Open();
        Assert.Equal("استقالة", departure.Reason);
        Assert.Equal((DepartureStatus.Open, DepartureDecision.Pending), (departure.Status, departure.Decision));
        Assert.False(departure.BlocksAccess(Now));
        Assert.False(departure.InHandover(Now));
        Assert.Throws<DomainException>(() => departure.Complete(Ceo, Now, null));
    }

    [Fact]
    public void A_stopped_account_is_blocked_at_once()
    {
        var departure = Open();
        departure.Stop(Ceo, Now, "فوراً");
        Assert.True(departure.BlocksAccess(Now));
        Assert.False(departure.InHandover(Now));
        Assert.Equal((Ceo, Now, "فوراً"), (departure.DecidedById, departure.DecidedAt, departure.DecisionNote));
    }

    [Fact]
    public void A_handover_is_narrow_and_stops_by_itself_at_its_end()
    {
        var departure = Open();
        var until = Now.AddDays(3);
        departure.AllowHandover(Ceo, Now, until, ["leads.manage", "grants.view", "leads.manage"], null);

        Assert.Equal(["grants.view", "leads.manage"], departure.HandoverPermissions);
        Assert.True(departure.InHandover(Now));
        Assert.False(departure.BlocksAccess(until.AddSeconds(-1)));
        // R09-04 acceptance: the moment it ends, the account is blocked.
        Assert.True(departure.BlocksAccess(until));
        Assert.False(departure.InHandover(until));

        // The management can still cut it short.
        departure.Stop(Ceo, Now.AddDays(1), null);
        Assert.True(departure.BlocksAccess(Now.AddDays(1)));
        Assert.Empty(departure.HandoverPermissions);
        Assert.Null(departure.HandoverUntil);
    }

    [Fact]
    public void A_handover_ends_in_the_future_and_within_the_limit()
    {
        var departure = Open();
        Assert.Throws<DomainException>(() => departure.AllowHandover(Ceo, Now, Now, [], null));
        Assert.Throws<DomainException>(() => departure.AllowHandover(Ceo, Now, Now.AddDays(Departure.MaxHandoverDays).AddSeconds(1), [], null));
        departure.AllowHandover(Ceo, Now, Now.AddDays(Departure.MaxHandoverDays), [], null);
        Assert.Equal(DepartureDecision.Handover, departure.Decision);
    }

    [Fact]
    public void A_closed_departure_no_longer_touches_the_account_or_changes()
    {
        var completed = Open();
        completed.Stop(Ceo, Now, null);
        completed.Complete(Ceo, Now, "تمت التصفية");
        Assert.Equal((DepartureStatus.Completed, "تمت التصفية", Ceo), (completed.Status, completed.SettlementNote, completed.ClosedById));
        Assert.False(completed.BlocksAccess(Now));
        Assert.Throws<DomainException>(() => completed.Stop(Ceo, Now, null));
        Assert.Throws<DomainException>(() => completed.Cancel(Ceo, Now, "x"));

        var cancelled = Open();
        cancelled.Stop(Ceo, Now, null);
        Assert.Throws<DomainException>(() => cancelled.Cancel(Ceo, Now, " "));
        cancelled.Cancel(Ceo, Now, "بقي في العمل");
        Assert.Equal(DepartureStatus.Cancelled, cancelled.Status);
        Assert.False(cancelled.BlocksAccess(Now));
        Assert.Throws<DomainException>(() => cancelled.Complete(Ceo, Now, null));
    }

    [Fact]
    public void An_asset_stays_on_record_after_it_is_given_back()
    {
        var asset = new EmployeeAsset(Guid.NewGuid(), AssetKind.Device, " لابتوب ", " SN-1 ", Today, null, Hr);
        Assert.Equal(("لابتوب", "SN-1"), (asset.Name, asset.Identifier));
        Assert.True(asset.IsHeld);

        asset.Update(AssetKind.Key, "مفتاح المكتب", null, "نسخة 2");
        Assert.Equal((AssetKind.Key, "مفتاح المكتب", (string?)null, "نسخة 2"), (asset.Kind, asset.Name, asset.Identifier, asset.Note));

        Assert.Throws<DomainException>(() => asset.Return(Today.AddDays(-1), null, Hr));
        asset.Return(Today.AddDays(2), "سُلّم", Hr);
        Assert.False(asset.IsHeld);
        Assert.Equal((Today.AddDays(2), "سُلّم", Hr), (asset.ReturnedOn, asset.ReturnNote, asset.ReturnedToId));
        Assert.Throws<DomainException>(() => asset.Return(Today.AddDays(3), null, Hr));
        Assert.Throws<DomainException>(() => asset.Update(AssetKind.Key, "x", null, null));
    }

    [Fact]
    public void An_asset_needs_a_name_a_kind_and_reasonable_lengths()
    {
        Assert.Throws<DomainException>(() => new EmployeeAsset(Guid.NewGuid(), AssetKind.Device, " ", null, Today, null, Hr));
        Assert.Throws<DomainException>(() => new EmployeeAsset(Guid.NewGuid(), (AssetKind)99, "x", null, Today, null, Hr));
        Assert.Throws<DomainException>(() =>
            new EmployeeAsset(Guid.NewGuid(), AssetKind.Device, new string('x', EmployeeAsset.MaxNameLength + 1), null, Today, null, Hr));
    }

    [Fact]
    public void Unfinished_work_can_be_handed_to_someone_else_but_finished_work_stays()
    {
        var leaver = Guid.NewGuid();
        var other = Guid.NewGuid();
        var task = new WorkTask("متابعة", Department.Sales, Ceo, leaver, null, TaskPriority.Normal, false);
        task.Reassign(other);
        Assert.Equal(other, task.AssigneeId);

        task.Complete(other, Now);
        Assert.Throws<DomainException>(() => task.Reassign(leaver));
        Assert.Equal(other, task.CompletedById);
    }
}
