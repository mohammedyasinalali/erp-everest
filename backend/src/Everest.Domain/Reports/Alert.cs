using Everest.Domain.Common;

namespace Everest.Domain.Reports;

/// <summary>What an instant alert is about (R12-03).</summary>
public enum AlertKind
{
    /// <summary>A partner paid a commission amount at or above the threshold.</summary>
    LargeCollection,

    /// <summary>An agent payout at or above the threshold was approved.</summary>
    LargePayout,

    /// <summary>Cashback at or above the threshold was approved on an offer.</summary>
    LargeCashback,

    /// <summary>A commission loss was written off (always, whatever the amount).</summary>
    LossApproved,

    /// <summary>A commission was entered at an amount other than the agreement's.</summary>
    CommissionOverridden,

    /// <summary>An agreement version came into force.</summary>
    AgreementActivated,

    /// <summary>A company account's position (and so its permissions) changed.</summary>
    PositionChanged,

    /// <summary>A student's passport was changed after it was first set.</summary>
    PassportChanged,

    /// <summary>Company money paid out at or above the threshold (R07).</summary>
    LargeCashPayment,

    /// <summary>A cash count didn't match the books (always, whatever the amount: R07-05).</summary>
    CashDifference,

    /// <summary>Two parties' obligations were settled against each other without cash (always: R07-03).</summary>
    TwoPartySettlement,
}

/// <summary>
/// One instant alert, kept so the management can see what was raised and when. The data holds names, amounts and
/// links, never passport numbers or salaries.
/// </summary>
public class Alert : Entity
{
    public AlertKind Kind { get; private set; }

    public Dictionary<string, string> Data { get; private set; } = [];

    public string? Link { get; private set; }

    public DateTimeOffset At { get; private set; }

    public Guid? ById { get; private set; }

    /// <summary>The threshold policy version a large-amount alert was raised under.</summary>
    public int? PolicyVersion { get; private set; }

    private Alert()
    {
    }

    public Alert(AlertKind kind, Dictionary<string, string> data, string? link, DateTimeOffset at, Guid? byUserId, int? policyVersion)
    {
        Kind = kind;
        Data = data;
        Link = link;
        At = at;
        ById = byUserId;
        PolicyVersion = policyVersion;
    }
}

/// <summary>
/// What counts as a large amount, per currency, as the CEO set it. Every change is a new version: the old ones stay
/// so each alert can be traced to the rule it was raised under.
/// </summary>
public class AlertPolicy : Entity
{
    public int Version { get; private set; }

    /// <summary>Currency → the smallest amount that alerts. A currency left out never alerts on size.</summary>
    public Dictionary<Currency, decimal> LargeAmounts { get; private set; } = [];

    public Guid SetById { get; private set; }

    public DateTimeOffset SetAt { get; private set; }

    private AlertPolicy()
    {
    }

    public AlertPolicy(int version, Dictionary<Currency, decimal> largeAmounts, Guid byUserId, DateTimeOffset at)
    {
        if (largeAmounts.Values.Any(v => v <= 0 || decimal.Round(v, 2) != v))
        {
            throw new DomainException("Each threshold must be above zero, with at most two decimals.");
        }

        Version = version;
        LargeAmounts = largeAmounts;
        SetById = byUserId;
        SetAt = at;
    }

    public bool IsLarge(Currency currency, decimal amount) =>
        LargeAmounts.TryGetValue(currency, out var limit) && amount >= limit;
}
