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

    /// <summary>
    /// The commission by nationality, degree, faculty, language and semester, and for a company by university (R04-02).
    /// With any rule, the rules alone decide and <see cref="Rate"/> is 0: a student none of them fits is worked out by
    /// hand. Without, every student gets <see cref="Rate"/>.
    /// </summary>
    public List<AgreementRule> Rules { get; private set; } = [];

    /// <summary>
    /// The partner alone brings the students it covers to the university (الحصرية): sending one another way is an
    /// exception that needs its reason.
    /// </summary>
    public bool Exclusive { get; private set; }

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
            Rules = [.. Rules],
            Exclusive = Exclusive,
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
        IEnumerable<AgreementRule> rules,
        bool exclusive,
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
        var covered = universityIds.Distinct().ToList();
        var checkedRules = rules.Select((r, i) => r.Checked(i)).ToList();
        for (var i = 0; i < checkedRules.Count; i++)
        {
            CheckRate(checkedRules[i].RateKind, checkedRules[i].Rate, $"The commission of rule {i + 1}", $"rules[{i}].rate");
            // A university's own agreement is about that one university: only a company's rules tell universities apart.
            if (checkedRules[i].Universities!.Except(covered).Any())
            {
                throw new DomainException(
                    $"Rule {i + 1} names a university this version doesn't cover.", $"rules[{i}].universities");
            }
        }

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
        Rate = checkedRules.Count == 0 ? rate : 0;
        Rules = checkedRules;
        Exclusive = exclusive;
        Discounts = list;
        Conditions = conditions.Distinct().ToList();
        Collection = collection;
        UniversityIds = covered;
        Exceptions = Guard.Optional(exceptions);
        Notes = Guard.Optional(notes);
    }

    /// <summary>Whether it applies on <paramref name="day"/>.</summary>
    public bool AppliesOn(DateOnly day) => day >= EffectiveFrom && (EndsOn is null || day <= EndsOn);

    /// <summary>Whether these terms say what this student gives: always without rules, else when one of them fits.</summary>
    public bool Fits(AgreementSubject subject) => Rules.Count == 0 || RuleFor(subject) is not null;

    /// <summary>
    /// The commission these terms give: the discounts are taken off the base in order, then the rate applies.
    /// Null when it's to be worked out by hand (no rule fits the student, or the amount is in another currency) or, for
    /// a commission on what was paid, nothing was paid yet.
    /// </summary>
    public Money? Calculate(Money fee, Money? paid, AgreementSubject subject) =>
        Rules.Count == 0 ? Calculate(fee, paid, RateKind, Rate)
        : RuleFor(subject) is { } rule ? Calculate(fee, paid, rule.RateKind, rule.Rate)
        : null;

    /// <summary>What <paramref name="amount"/> gives, by one of the rules when there are any: a worked example.</summary>
    public Money? Example(Money amount, int rule = 0) =>
        Rules.Count == 0 ? Calculate(amount, amount, RateKind, Rate)
        : rule >= 0 && rule < Rules.Count ? Calculate(amount, amount, Rules[rule].RateKind, Rules[rule].Rate)
        : null;

    private AgreementRule? RuleFor(AgreementSubject subject) => Rules.FirstOrDefault(r => r.Fits(subject));

    private Money? Calculate(Money fee, Money? paid, RateKind rateKind, decimal rate)
    {
        var basis = Base == CommissionBase.TuitionFee ? fee : paid;
        if (basis is null || basis.Currency != Currency)
        {
            return null;
        }

        if (rateKind == RateKind.FixedAmount)
        {
            return new Money(rate, Currency);
        }

        var net = basis.Amount;
        foreach (var d in Discounts)
        {
            net -= d.Kind == RateKind.Percent ? net * d.Value / 100 : d.Value;
        }

        net = Math.Max(net, 0);
        return new Money(decimal.Round(net * rate / 100, 2, MidpointRounding.AwayFromZero), Currency);
    }

    internal void CheckComplete(PartnerKind kind)
    {
        if (Rules.Count == 0 && Rate <= 0)
        {
            throw new DomainException("Set the commission before putting the version in force.", "rate");
        }

        if (Rules.FindIndex(r => r.Rate <= 0) is >= 0 and var empty)
        {
            throw new DomainException("Set the commission of every rule before putting the version in force.", $"rules[{empty}].rate");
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
