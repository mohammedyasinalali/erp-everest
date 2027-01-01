using Everest.Api.Common;
using Everest.Domain.Common;

namespace Everest.Api.Reports;

public record SeasonRow(Guid Id, string Name, DateOnly StartsOn, DateOnly EndsOn, int Target);

/// <param name="Day">Which day of the season today is (0 before it starts, the length after it ends).</param>
public record SeasonView(Guid Id, string Name, DateOnly StartsOn, DateOnly EndsOn, int Target, int Day, int Length, int DaysLeft);

/// <summary>Not available until the finance module records cash and the approved monthly spending (R08-03).</summary>
/// <summary>Liquidity per currency (R08-03). Unavailable ("noLocations") until the treasury has a location.</summary>
public record LiquidityView(bool Available, string? Unavailable, List<Everest.Api.Treasury.LiquidityLine> Lines);

/// <param name="Status">Due (approved, owed) or PayoutRequested.</param>
public record CommitmentLine(string Status, MoneyDto Amount, int Count);

public record ApprovalItem(string Kind, int Count, string Link);

/// <param name="Confirmed">Still owed on commissions the deputy confirmed.</param>
/// <param name="Expected">Owed if commissions not yet confirmed go through as entered.</param>
public record ReceivablesView(List<MoneyDto> Confirmed, List<MoneyDto> Expected);

public record CollectionLine(Currency Currency, decimal Cash, decimal RestrictedBalance, decimal Scholarships, decimal Total);

/// <summary>
/// Commercial profit on the period's registrations, per currency: Everest's commission after approved losses,
/// minus the agents' shares, the approved cashback and what the students' services cost beyond what they paid for them
/// (<see cref="Services"/>, R02-03). <see cref="Confirmed"/> is the part already confirmed.
/// </summary>
public record ProfitLine(Currency Currency, decimal Partner, decimal Confirmed, decimal AgentShares, decimal Cashback, decimal Services, decimal Profit);

/// <summary>
/// What the company owns less what it owes, per currency (R08-03), before the founder's own account: money held for others
/// isn't in it, and neither is a commission not confirmed yet.
/// </summary>
/// <param name="Cash">In its safes, custodies and banks, with what is on its way to them.</param>
/// <param name="OwedToUs">Debts and advances still open.</param>
/// <param name="Commissions">Confirmed by the partners and not collected.</param>
/// <param name="Grants">In stock, at their capital.</param>
/// <param name="OwedByUs">What it owes, agents and salaries included.</param>
public record NetAssetsLine(
    Currency Currency, decimal Cash, decimal OwedToUs, decimal Commissions, decimal Grants, decimal Assets, decimal OwedByUs, decimal Total);

/// <param name="Applicants">Distinct students behind the applications.</param>
/// <param name="RegisteredPeople">Distinct students behind the registrations.</param>
public record CountsView(int Applications, int Applicants, int Registrations, int RegisteredPeople);

/// <param name="RequiredDaily">Null once the season is over: then <see cref="Shortfall"/> applies.</param>
public record PaceView(int Achieved, int Remaining, int? RequiredDaily, int Shortfall, bool Reached);

/// <summary>Both measures side by side until the CEO decides whether the target counts people or registrations.</summary>
public record TargetView(int Target, int DaysLeft, bool Ended, PaceView People, PaceView Registrations);

/// <param name="Percent">Null when the earlier figure is zero: the difference alone, never a misleading rate.</param>
public record MetricChange(string Metric, int Current, int? Previous, int? Difference, decimal? Percent);

/// <param name="Span">Day, Month, Year or Season: each against the same elapsed part of the one before.</param>
/// <param name="Unavailable">noData (nothing recorded that far back), noPreviousSeason or notStarted.</param>
public record ComparisonView(
    string Span, DateOnly From, DateOnly To, DateOnly? PreviousFrom, DateOnly? PreviousTo, string? Unavailable, List<MetricChange> Metrics);

/// <summary>The management dashboard (R12-01, R12-02). Every figure has a details list that adds up to it.</summary>
public record ManagementSummary(
    DateTimeOffset GeneratedAt,
    DateOnly Today,
    string Period,
    DateOnly From,
    DateOnly To,
    SeasonView? Season,
    List<SeasonRow> Seasons,
    DateOnly? DataSince,
    LiquidityView Liquidity,
    List<NetAssetsLine> NetAssets,
    List<CommitmentLine> Commitments,
    List<ApprovalItem> Approvals,
    ReceivablesView Receivables,
    List<CollectionLine> Collections,
    List<ProfitLine> Profit,
    CountsView Counts,
    TargetView? Target,
    List<ComparisonView> Comparisons,
    List<AgingLine>? Aging = null);

public enum AgingGroup
{
    /// <summary>Debts and advances owed to the company.</summary>
    OwedToUs,

    /// <summary>What partners still owe on open commissions, by the day it is expected.</summary>
    Commissions,

    /// <summary>What the company owes.</summary>
    OwedByUs,
}

/// <summary>
/// How late what is still open is, in one currency (R08-03). Each amount is in exactly one column: not due yet (or due
/// today), 1 to 30 days late, 31 to 60, 61 to 90, older, or with no date set.
/// </summary>
public record AgingLine(
    AgingGroup Group, Currency Currency, decimal NotDue, decimal Late30, decimal Late60, decimal Late90, decimal Older, decimal NoDate, decimal Total);

/// <param name="Part">Which part of the figure it belongs to, when it has several.</param>
public record DetailRow(string Title, string? Subtitle, DateOnly? Date, MoneyDto? Amount, string Link, string? Part = null);

/// <summary>One part of a list whose rows aren't all in its card, totalled by itself.</summary>
public record DetailPart(string Part, int Count, List<MoneyDto> Sums);

/// <param name="Count">How many rows there are in all (only the first ones are listed).</param>
/// <param name="Sums">Per currency: equals the card with the same filters.</param>
/// <param name="Parts">
/// Only for a list that holds more than its card counts. What partners owe is listed whole, but its card is what was
/// confirmed: the confirmed rows and the expected ones are each counted and totalled apart, and <paramref name="Sums"/>
/// is the confirmed part.
/// </param>
public record DetailsPage(
    string Metric, DateOnly From, DateOnly To, int Count, List<MoneyDto> Sums, List<DetailRow> Rows, List<DetailPart>? Parts = null);

public record SaveSeasonRequest(string? Name, DateOnly StartsOn, DateOnly EndsOn, int Target);

public record DailyReportRow(
    Guid Id, DateOnly Date, string Trigger, DateTimeOffset GeneratedAt, DateTimeOffset? DeliveredAt, int DeliveryAttempts, string? DeliveryError);

public record DailyReportView(DailyReportRow Report, System.Text.Json.JsonElement Content);

public record AlertRow(Guid Id, string Kind, Dictionary<string, string> Data, string? Link, DateTimeOffset At, string? By, int? PolicyVersion);

public record AlertPolicyView(int Version, Dictionary<Currency, decimal> LargeAmounts, string? SetBy, DateTimeOffset? SetAt);

public record SaveAlertPolicyRequest(Dictionary<Currency, decimal>? LargeAmounts);
