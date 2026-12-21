using Everest.Domain.Common;

namespace Everest.Domain.Partners;

public enum AgreementStatus
{
    /// <summary>Being written: can be changed or deleted.</summary>
    Draft,

    /// <summary>In force: locked. Any change is a new version.</summary>
    Active,

    /// <summary>Replaced or ended: kept for the applications that went through it.</summary>
    Ended,
}

/// <summary>Which date of a student decides the version that applies (أساس السريان).</summary>
public enum EffectiveBasis
{
    ApplicationDate,
    PaymentDate,
    RegistrationDate,
}

/// <summary>What the commission is worked out from.</summary>
public enum CommissionBase
{
    /// <summary>The program's yearly fee agreed for the student.</summary>
    TuitionFee,

    /// <summary>What the student actually paid the university.</summary>
    AmountPaid,
}

public enum RateKind
{
    Percent,
    FixedAmount,
}

/// <summary>How the partner pays (نوع التحصيل): money, a balance usable only with them, or scholarships.</summary>
public enum CollectionType
{
    Cash,
    RestrictedBalance,
    Scholarships,
}

/// <summary>What has to be shown before the commission is owed (شروط الاستحقاق, R04-03).</summary>
public enum EligibilityCondition
{
    PaymentProof,
    AcceptanceCode,
    EnrollmentConfirmed,
    LanguagePassed,
    FirstYearOnly,
    Reconciled,
}

/// <summary>A deduction from the base before the commission, applied in its place in the list (ترتيب الخصومات).</summary>
public sealed record AgreementDiscount(string Label, RateKind Kind, decimal Value);

/// <summary>
/// One version of a partner's terms (R04-02, R04-03). Locked once in force: an application keeps the version it
/// went through, so a later version never changes a commission already worked out.
/// </summary>
public class Agreement : Entity
{
    public Guid PartnerId { get; private set; }

    public Partner Partner { get; private set; } = null!;

    /// <summary>1, 2, 3… per partner.</summary>
    public int Version { get; private set; }

    public AgreementStatus Status { get; private set; } = AgreementStatus.Draft;

    public DateOnly EffectiveFrom { get; private set; }

    public EffectiveBasis EffectiveBasis { get; private set; } = EffectiveBasis.ApplicationDate;

    /// <summary>The last day it applies, when it has one (or the day before the next version started).</summary>
    public DateOnly? EndsOn { get; private set; }

    public Currency Currency { get; private set; }

    public CommissionBase Base { get; private set; } = CommissionBase.TuitionFee;

    public RateKind RateKind { get; private set; } = RateKind.Percent;

    /// <summary>The percent (e.g. 15 for 15%) or the fixed amount per student, in <see cref="Currency"/>.</summary>
    public decimal Rate { get; private set; }

    public List<AgreementDiscount> Discounts { get; private set; } = [];

    public List<EligibilityCondition> Conditions { get; private set; } = [];

    public CollectionType Collection { get; private set; } = CollectionType.Cash;

    /// <summary>For a company: the universities it places students at under this version.</summary>
    public List<Guid> UniversityIds { get; private set; } = [];

    /// <summary>Faculties, programs or cases it doesn't cover (الاستثناءات).</summary>
    public string? Exceptions { get; private set; }

    public string? Notes { get; private set; }

    public Guid? ActivatedById { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    private Agreement()
    {
    }

    internal Agreement(Partner partner, int version, Currency currency, DateOnly effectiveFrom)
    {
        Partner = partner;
        PartnerId = partner.Id;
        Version = version;
        Currency = currency;
        EffectiveFrom = effectiveFrom;
    }

    internal Agreement CopyAsDraft(int version, DateOnly effectiveFrom) =>
        new(Partner, version, Currency, effectiveFrom)
        {
            EffectiveBasis = EffectiveBasis,
            Base = Base,
            RateKind = RateKind,
            Rate = Rate,
            Discounts = [.. Discounts],
            Conditions = [.. Conditions],
            Collection = Collection,
            UniversityIds = [.. UniversityIds],
            Exceptions = Exceptions,
            Notes = Notes,
        };

    /// <summary>Changes a draft's terms. A version in force is never changed.</summary>
    public void SetTerms(
        DateOnly effectiveFrom,
        EffectiveBasis effectiveBasis,
        DateOnly? endsOn,
        Currency currency,
        CommissionBase commissionBase,
        RateKind rateKind,
        decimal rate,
        IEnumerable<AgreementDiscount> discounts,
        IEnumerable<EligibilityCondition> conditions,
        CollectionType collection,
        IEnumerable<Guid> universityIds,
        string? exceptions,
        string? notes)
    {
        if (Status != AgreementStatus.Draft)
        {
            throw new DomainException("A version in force can't be changed: make a new version.");
        }

        if (endsOn is { } end && end < effectiveFrom)
        {
            throw new DomainException("The end date is before the start.", "endsOn");
        }

        CheckRate(rateKind, rate, "The commission", "rate");
        var list = discounts.Select((d, i) => d with { Label = Guard.Required(d.Label, "Discount", $"discounts[{i}].label") }).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            CheckRate(list[i].Kind, list[i].Value, $"The discount \"{list[i].Label}\"", $"discounts[{i}].value");
        }

        EffectiveFrom = effectiveFrom;
        EffectiveBasis = effectiveBasis;
        EndsOn = endsOn;
        Currency = currency;
        Base = commissionBase;
        RateKind = rateKind;
        Rate = rate;
        Discounts = list;
        Conditions = conditions.Distinct().ToList();
        Collection = collection;
        UniversityIds = universityIds.Distinct().ToList();
        Exceptions = Guard.Optional(exceptions);
        Notes = Guard.Optional(notes);
    }

    /// <summary>Whether it applies on <paramref name="day"/>.</summary>
    public bool AppliesOn(DateOnly day) => day >= EffectiveFrom && (EndsOn is null || day <= EndsOn);

    /// <summary>
    /// The commission these terms give: the discounts are taken off the base in order, then the rate applies.
    /// Null when the amount is in another currency (to be worked out by hand) or, for a commission on what was
    /// paid, nothing was paid yet.
    /// </summary>
    public Money? Calculate(Money fee, Money? paid = null)
    {
        var basis = Base == CommissionBase.TuitionFee ? fee : paid;
        if (basis is null || basis.Currency != Currency)
        {
            return null;
        }

        if (RateKind == RateKind.FixedAmount)
        {
            return new Money(Rate, Currency);
        }

        var net = basis.Amount;
        foreach (var d in Discounts)
        {
            net -= d.Kind == RateKind.Percent ? net * d.Value / 100 : d.Value;
        }

        net = Math.Max(net, 0);
        return new Money(decimal.Round(net * Rate / 100, 2, MidpointRounding.AwayFromZero), Currency);
    }

    internal void CheckComplete(PartnerKind kind)
    {
        if (Rate <= 0)
        {
            throw new DomainException("Set the commission before putting the version in force.", "rate");
        }

        if (kind == PartnerKind.Company && UniversityIds.Count == 0)
        {
            throw new DomainException("Choose the universities this company's agreement covers.", "universityIds");
        }
    }

    internal void MarkActive(Guid byUserId, DateTimeOffset at)
    {
        Status = AgreementStatus.Active;
        ActivatedById = byUserId;
        ActivatedAt = at;
    }

    /// <summary>Ends the version: it stays on file for the applications that went through it.</summary>
    public void End(DateOnly lastDay)
    {
        if (Status != AgreementStatus.Active)
        {
            throw new DomainException("Only the version in force can be ended.");
        }

        if (lastDay < EffectiveFrom.AddDays(-1))
        {
            throw new DomainException("The end date is before the start.", "lastDay");
        }

        Status = AgreementStatus.Ended;
        EndsOn = EndsOn is { } end && end < lastDay ? end : lastDay;
    }

    private static void CheckRate(RateKind kind, decimal value, string what, string field)
    {
        if (value < 0 || (kind == RateKind.Percent && value > 100))
        {
            throw new DomainException($"{what} must be between 0 and 100%.", field);
        }

        if (decimal.Round(value, 2) != value)
        {
            throw new DomainException($"{what} can have at most two decimal places.", field);
        }
    }
}
