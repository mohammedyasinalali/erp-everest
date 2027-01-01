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

/// <summary>
/// One sale (record SALE). The result is the price less the capital and direct costs. <c>Received</c> is what it
/// brought in, as cash or as another party paid for the company; cancelled, <c>Refund</c> of that is owed back in the
/// treasury and <c>Kept</c> is the rest, which stays in the grant result.
/// </summary>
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
    decimal? Owed,
    decimal? Received,
    decimal? Kept);

/// <summary>One attempt to use a grant at its university (R06-03). The student shows to those who see them.</summary>
public record GrantAttemptRow(
    Guid Id,
    DateOnly On,
    string? ApplicationCode,
    string? Student,
    GrantAttemptOutcome Outcome,
    DateOnly? AnsweredOn,
    string? Note,
    string? RecordedBy);

/// <summary>The agreement a grant came under.</summary>
public record GrantAgreement(Guid Id, int Version, DateOnly EffectiveFrom, DateOnly? EndsOn);

/// <summary>Who a grant could have come from, with the agreements that cover its university.</summary>
public record GrantOrigin(Guid Id, string Name, List<GrantAgreement> Agreements);

/// <summary>A grant with everything that happened to it. <c>AttemptsUsed</c> counts against <c>AllowedAttempts</c>.</summary>
public record GrantDetail(
    GrantRow Grant,
    GrantAgreement? Agreement,
    int? AllowedAttempts,
    int AttemptsUsed,
    List<GrantAttemptRow> Attempts,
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
    List<GrantSaleRow> Sales,
    string? LegacyRef = null);

public record GrantStockTotal(Currency Currency, int Count, decimal Capital, decimal Nominal, decimal? Market, decimal ExpectedDifference);

/// <param name="BooksOpenedOn">
/// The day the books opened, if they have, for whoever enters grants. A grant entered into stock from before it, or
/// while they haven't opened, is opening stock and comes in with its reference in the old records (R08-01).
/// </param>
public record GrantsView(List<GrantRow> Rows, List<GrantStockTotal> Stock, DateOnly? BooksOpenedOn = null);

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
    SellGrantRequest? Sale,
    int? AllowedAttempts = null,
    string? LegacyRef = null);

public record GrantTermsRequest(
    Guid? PartnerId,
    Guid? AgreementId,
    int? AllowedAttempts,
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

public record GrantAttemptRequest([MaxLength(40)] string? Application, DateOnly? On, [MaxLength(1000)] string? Note);

public record GrantAnswerRequest(bool Accepted, DateOnly? On, [MaxLength(1000)] string? Note);

/// <summary>
/// Cancels a sale. <see cref="Refund"/> is how much of what it brought in goes back to the buyer, by the contract:
/// said whenever something came in (zero when the company keeps it all), and left out when nothing did.
/// </summary>
public record CancelSaleRequest(GrantSaleCancellation Reason, decimal? Refund, [MaxLength(1000)] string? Note, DateOnly? On);

public record SwapGrantRequest(
    Guid UniversityId,
    decimal NominalValue,
    DateOnly? On,
    DateOnly? ValidUntil,
    [MaxLength(500)] string? Faculties,
    [MaxLength(500)] string? Exceptions,
    [MaxLength(500)] string? Language,
    [MaxLength(1000)] string? Note,
    int? AllowedAttempts = null);

public record WithdrawGrantRequest(WithdrawalReason Reason, DateOnly? On, [MaxLength(1000)] string? Note);

/// <summary>A posted receipt with money not yet set against anything, to settle a paid sale.</summary>
public record GrantReceiptOption(Guid Id, DateOnly On, decimal Amount, decimal Free, Currency Currency, string? Party, string? Note);

/// <summary>Something the company owes an agent, which a grant sale can be set against.</summary>
public record GrantOffsetOption(Guid Id, DateOnly OpenedOn, decimal Balance, Currency Currency, string Reason);

/// <summary>
/// The disposal result for one group (R06-04): sales, their capital and costs, the losses on withdrawn grants, and what
/// was kept of what sales cancelled in that time had brought in, their grants being back in stock.
/// </summary>
public record GrantResultLine(string Key, Currency Currency, int Sales, decimal Revenue, decimal Capital, decimal DirectCosts, decimal Result,
    int Withdrawn, decimal WithdrawnLoss, int Cancelled, decimal Kept, decimal Net);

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
