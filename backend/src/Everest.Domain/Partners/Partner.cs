using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Domain.Partners;

/// <summary>Who pays Everest a commission: a university itself, or a company that places students at several.</summary>
public enum PartnerKind
{
    University,
    Company,
}

/// <summary>
/// A paying party (الجهة, R04): a university, or an intermediary company. Its terms live in numbered agreement
/// versions; an application is tied to the version it went through, so changing terms never rewrites the past.
/// </summary>
public class Partner : Entity
{
    private readonly List<Agreement> _agreements = [];

    public string Name { get; private set; } = null!;

    public PartnerKind Kind { get; private set; }

    /// <summary>For a university partner: the university in the catalog it is.</summary>
    public Guid? UniversityId { get; private set; }

    public University? University { get; private set; }

    public string? Country { get; private set; }

    public string? Contact { get; private set; }

    public string? Notes { get; private set; }

    public IReadOnlyCollection<Agreement> Agreements => _agreements;

    /// <summary>The version in force now, if any.</summary>
    public Agreement? ActiveAgreement => _agreements.SingleOrDefault(a => a.Status == AgreementStatus.Active);

    private Partner()
    {
    }

    /// <summary>A university as a partner: named and placed as in the catalog.</summary>
    public static Partner ForUniversity(University university, string? contact = null, string? notes = null) =>
        new()
        {
            Kind = PartnerKind.University,
            University = university,
            UniversityId = university.Id,
            Name = university.Name,
            Country = university.Country,
            Contact = Guard.Optional(contact),
            Notes = Guard.Optional(notes),
        };

    public static Partner Company(string name, string? country, string? contact = null, string? notes = null) =>
        new()
        {
            Kind = PartnerKind.Company,
            Name = Guard.Required(name, nameof(Name)),
            Country = Guard.Optional(country),
            Contact = Guard.Optional(contact),
            Notes = Guard.Optional(notes),
        };

    public void Update(string name, string? country, string? contact, string? notes)
    {
        Name = Guard.Required(name, nameof(Name));
        Country = Guard.Optional(country);
        Contact = Guard.Optional(contact);
        Notes = Guard.Optional(notes);
    }

    /// <summary>
    /// A new draft version: a copy of the latest one to change, or empty terms for the first. Only one draft at a time.
    /// </summary>
    public Agreement NewDraft(Currency currency, DateOnly effectiveFrom)
    {
        if (_agreements.Any(a => a.Status == AgreementStatus.Draft))
        {
            throw new DomainException("Finish or delete the draft version first.");
        }

        var latest = _agreements.MaxBy(a => a.Version);
        var draft = latest is null
            ? new Agreement(this, 1, currency, effectiveFrom)
            : latest.CopyAsDraft(latest.Version + 1, effectiveFrom);
        _agreements.Add(draft);
        return draft;
    }

    /// <summary>
    /// Puts a draft in force. The version in force until now ends the day before, so there is never a gap or an
    /// overlap, and applications already tied to it keep it.
    /// </summary>
    public void Activate(Agreement draft, Guid byUserId, DateTimeOffset at)
    {
        if (!_agreements.Contains(draft))
        {
            throw new DomainException("That version belongs to another partner.");
        }

        if (draft.Status != AgreementStatus.Draft)
        {
            throw new DomainException("Only a draft can be put in force.");
        }

        draft.CheckComplete(Kind);

        // Versions follow each other: a new one never reaches back over an earlier one.
        if (_agreements.Where(a => a != draft).Any(a => draft.EffectiveFrom <= a.EffectiveFrom || draft.EffectiveFrom <= a.EndsOn))
        {
            throw new DomainException("The new version must start after the earlier versions.", "effectiveFrom");
        }

        ActiveAgreement?.End(draft.EffectiveFrom.AddDays(-1));

        draft.MarkActive(byUserId, at);
    }

    public void DeleteDraft(Agreement draft)
    {
        if (draft.Status != AgreementStatus.Draft)
        {
            throw new DomainException("Only a draft can be deleted; a version that was in force is kept.");
        }

        _agreements.Remove(draft);
    }

    /// <summary>Whether this partner's terms can apply to a student at <paramref name="universityId"/>.</summary>
    public bool Covers(Agreement agreement, Guid universityId) =>
        Kind == PartnerKind.University ? UniversityId == universityId : agreement.UniversityIds.Contains(universityId);
}
