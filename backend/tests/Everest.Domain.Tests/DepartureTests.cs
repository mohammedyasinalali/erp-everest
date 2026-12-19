using Everest.Domain.Common;
using Everest.Domain.Employees;

namespace Everest.Domain.Tests;

/// <summary>What an employee holds, and their leaving (owner spec R09-04).</summary>
public class DepartureTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 11, 16);
    private static readonly Guid Admin = Guid.NewGuid();

    private static Departure New() => new(Guid.NewGuid(), Day.AddDays(14), "Resigned", Admin, Now);

    [Fact]
    public void A_handover_leaves_a_narrow_scope_until_its_time_then_blocks_the_account()
    {
        var d = New();
        Assert.False(d.BlocksAccess(Now) || d.InHandover(Now));

        d.AllowHandover(Admin, Now, Now.AddDays(3), ["tasks", "files", "tasks"], null);
        Assert.Equal(["files", "tasks"], d.HandoverPermissions);
        Assert.True(d.InHandover(Now.AddDays(3).AddSeconds(-1)));
        Assert.False(d.BlocksAccess(Now.AddDays(1)));
        Assert.True(d.BlocksAccess(Now.AddDays(3)));
        Assert.False(d.InHandover(Now.AddDays(3)));
    }

    [Fact]
    public void A_handover_is_bounded_and_stopping_blocks_at_once()
    {
        var d = New();
        Assert.Throws<DomainException>(() => d.AllowHandover(Admin, Now, Now, [], null));
        Assert.Throws<DomainException>(() => d.AllowHandover(Admin, Now, Now.AddDays(Departure.MaxHandoverDays + 1), [], null));
        Assert.Equal(DepartureDecision.Pending, d.Decision);

        d.AllowHandover(Admin, Now, Now.AddDays(5), ["tasks"], null);
        d.Stop(Admin, Now.AddDays(1), "Cut short");
        Assert.Equal((DepartureDecision.Stop, null), (d.Decision, d.HandoverUntil));
        Assert.Empty(d.HandoverPermissions);
        Assert.True(d.BlocksAccess(Now.AddDays(1)));
    }

    [Fact]
    public void It_closes_only_after_the_decision_and_a_closed_one_blocks_nothing()
    {
        var d = New();
        Assert.Throws<DomainException>(() => d.Complete(Admin, Now, null));
        d.Stop(Admin, Now, null);
        d.Complete(Admin, Now, "Final pay settled");
        Assert.Equal((DepartureStatus.Completed, "Final pay settled"), (d.Status, d.SettlementNote));
        Assert.False(d.BlocksAccess(Now));
        Assert.Throws<DomainException>(() => d.Stop(Admin, Now, null));
        Assert.Throws<DomainException>(() => d.Cancel(Admin, Now, "x"));

        var stays = New();
        Assert.Throws<DomainException>(() => stays.Cancel(Admin, Now, " "));
        stays.Stop(Admin, Now, null);
        stays.Cancel(Admin, Now, "Stays");
        Assert.Equal(DepartureStatus.Cancelled, stays.Status);
        Assert.False(stays.BlocksAccess(Now));
    }

    [Fact]
    public void An_asset_is_given_back_once_on_or_after_its_day_and_stays_on_record()
    {
        var asset = new EmployeeAsset(Guid.NewGuid(), AssetKind.Device, " Laptop ", "SN-1", Day, null, Admin);
        Assert.Equal(("Laptop", true), (asset.Name, asset.IsHeld));
        Assert.Throws<DomainException>(() => new EmployeeAsset(Guid.NewGuid(), AssetKind.Key, " ", null, Day, null, Admin));
        Assert.Throws<DomainException>(() => asset.Return(Day.AddDays(-1), null, Admin));

        asset.Return(Day.AddDays(2), "Lost, replaced", Admin);
        Assert.Equal((false, "Lost, replaced"), (asset.IsHeld, asset.ReturnNote));
        Assert.Throws<DomainException>(() => asset.Return(Day.AddDays(3), null, Admin));
        Assert.Throws<DomainException>(() => asset.Update(AssetKind.Key, "Key", null, null));
    }
}
