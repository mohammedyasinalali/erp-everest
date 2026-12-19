using System.ComponentModel.DataAnnotations;
using Everest.Domain.Common;
using Everest.Domain.Grants;

namespace Everest.Api.Grants;

/// <summary>One grant as the stock list shows it (record SCH).</summary>
public record GrantRow(
    Guid Id,
    int Number,
    GrantSource Source,
    GrantStatus Status,
    Guid UniversityId,
    string University,
    Guid? PartnerId,
    string? Partner,
    Currency Currency,
    decimal NominalValue,
    decimal CashCost,
    decimal? Valuation,
    decimal? MarketPrice,
    DateOnly? MarketPriceOn,
    decimal? ExpectedDifference,
    decimal? LossFloor,
    DateOnly ReceivedOn,
    DateOnly? ValidUntil,
    int AgeDays,
    bool ExpiresSoon,
    bool Expired,
    string? Faculties,
    string? Language,
    int? ReplacesNumber,
    int? ReplacedByNumber,
    GrantSaleRow? Sale);

/// <summary>One sale (record SALE). The result is the price less the capital and direct costs.</summary>
public record GrantSaleRow(
    Guid Id,
    Guid GrantId,
    GrantSaleKind Kind,
    GrantBuyer Buyer,
    Guid? BuyerId,
    string BuyerName,
    string Seller,
    decimal Price,
    decimal Capital,
    decimal DirectCosts,
    decimal Result,
    Currency Currency,
    DateOnly SoldOn,
    string? DocumentRef,
    string? ApplicationCode,
    string? Student,
    GrantIssuance Issuance,
    DateOnly? DeliveredOn,
    bool LossApproved,
    GrantSaleStatus Status,
    GrantSaleCancellation? CancelledFor,
    DateOnly? CancelledOn,
    string? CancelReason,
    decimal? Refund,
    Guid? ObligationId,
    decimal? Owed);

/// <summary>A grant with everything that happened to it.</summary>
public record GrantDetail(
    GrantRow Grant,
    Guid? AgreementId,
    string? SourceReference,
    string? Exceptions,
    string? Note,
    string? ValuedBy,
    DateTimeOffset? ValuedAt,
    string? LossApprovedBy,
    string? LossNote,
    decimal? SwapDifference,
    Guid? ReplacesId,
    Guid? ReplacedById,
    WithdrawalReason? WithdrawnFor,
    DateOnly? WithdrawnOn,
    Guid? CommissionCollectionId,
    List<GrantSaleRow> Sales);

public record GrantStockTotal(Currency Currency, int Count, decimal Capital, decimal Nominal, decimal? Market, decimal ExpectedDifference);

public record GrantsView(List<GrantRow> Rows, List<GrantStockTotal> Stock);

public record SaveGrantRequest(
    GrantSource Source,
    Guid UniversityId,
    Currency Currency,
    decimal NominalValue,
    DateOnly? ReceivedOn,
    Guid? PartnerId,
    Guid? AgreementId,
    [MaxLength(500)] string? SourceReference,
    decimal CashCost,
    DateOnly? ValidUntil,
    [MaxLength(500)] string? Faculties,
    [MaxLength(500)] string? Exceptions,
    [MaxLength(500)] string? Language,
    [MaxLength(1000)] string? Note,
    SellGrantRequest? Sale);

public record GrantTermsRequest(
    [MaxLength(500)] string? Faculties,
    [MaxLength(500)] string? Exceptions,
    [MaxLength(500)] string? Language,
    DateOnly? ValidUntil,
    [MaxLength(500)] string? SourceReference,
    [MaxLength(1000)] string? Note);

public record GrantValueRequest(decimal Valuation);

public record GrantMarketRequest(decimal? Price, DateOnly? On);

public record GrantLossApprovalRequest(decimal Floor, [MaxLength(1000)] string? Note);

public record GrantLossRequest(decimal Price, [MaxLength(1000)] string? Note);

/// <summary>
/// A sale. Paid: a posted receipt (<see cref="MovementId"/>) settles it on the spot. Deferred: an agent owes it against
/// a document. Offset: it's set against what the company owes the agent (<see cref="OffsetObligationId"/>).
/// </summary>
public record SellGrantRequest(
    GrantSaleKind Kind,
    GrantBuyer Buyer,
    Guid? BuyerId,
    [MaxLength(500)] string? BuyerName,
    decimal Price,
    DateOnly? SoldOn,
    [MaxLength(500)] string? DocumentRef,
    decimal DirectCosts,
    [MaxLength(40)] string? Application,
    Guid? MovementId,
    Guid? OffsetObligationId,
    DateOnly? DueOn,
    [MaxLength(1000)] string? Note);

public record TrackSaleRequest([MaxLength(40)] string? Application, GrantIssuance Issuance, DateOnly? DeliveredOn);

public record CancelSaleRequest(GrantSaleCancellation Reason, decimal? Refund, [MaxLength(1000)] string? Note, DateOnly? On);

public record SwapGrantRequest(
    Guid UniversityId,
    decimal NominalValue,
    DateOnly? On,
    DateOnly? ValidUntil,
    [MaxLength(500)] string? Faculties,
    [MaxLength(500)] string? Exceptions,
    [MaxLength(500)] string? Language,
    [MaxLength(1000)] string? Note);

public record WithdrawGrantRequest(WithdrawalReason Reason, DateOnly? On, [MaxLength(1000)] string? Note);

/// <summary>A posted receipt with money not yet set against anything, to settle a paid sale.</summary>
public record GrantReceiptOption(Guid Id, DateOnly On, decimal Amount, decimal Free, Currency Currency, string? Party, string? Note);

/// <summary>Something the company owes an agent, which a grant sale can be set against.</summary>
public record GrantOffsetOption(Guid Id, DateOnly OpenedOn, decimal Balance, Currency Currency, string Reason);

/// <summary>The disposal result for one group (R06-04): sales, their capital and costs, and the losses on withdrawn grants.</summary>
public record GrantResultLine(string Key, Currency Currency, int Sales, decimal Revenue, decimal Capital, decimal DirectCosts, decimal Result,
    int Withdrawn, decimal WithdrawnLoss, decimal Net);

public record GrantAgeLine(Currency Currency, string Bucket, int Count, decimal Capital);

/// <summary>
/// Grant results (R06-04, R06-05): realised by source, university and month; the unsold stock at capital and market
/// price, apart from realised profit; and its age and expiry.
/// </summary>
public record GrantResultsView(
    DateOnly From,
    DateOnly To,
    List<GrantResultLine> BySource,
    List<GrantResultLine> ByUniversity,
    List<GrantResultLine> ByMonth,
    List<GrantResultLine> Total,
    List<GrantStockTotal> Stock,
    List<GrantAgeLine> Ages,
    List<GrantRow> ExpiringSoon);
