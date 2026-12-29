using Everest.Domain.Common;

namespace Everest.Domain.Agents;

/// <summary>
/// A market the company works in (R03-02): the Arab, Iranian and Turkmen ones to start with, and whichever the
/// management adds later. Every agent is in one market; an employee works with the markets given to their account.
/// </summary>
public class Market : Entity
{
    // The four markets the database starts with.
    public static readonly Guid ArabId = new("0199a000-0000-7000-8000-000000000001");
    public static readonly Guid IranianId = new("0199a000-0000-7000-8000-000000000002");
    public static readonly Guid TurkmenId = new("0199a000-0000-7000-8000-000000000003");

    /// <summary>محفظة المدير التنفيذي (المؤسس).</summary>
    public static readonly Guid FounderId = new("0199a000-0000-7000-8000-000000000004");

    public string NameAr { get; private set; } = null!;

    public string NameEn { get; private set; } = null!;

    public string NameTr { get; private set; } = null!;

    /// <summary>The founder's own agents: other markets' people don't see even their names.</summary>
    public bool IsFounder { get; private set; }

    /// <summary>A closed market takes no new agents or employees; what is in it stays as it was.</summary>
    public bool IsActive { get; private set; } = true;

    private Market()
    {
    }

    public Market(string nameAr, string nameEn, string nameTr) => Rename(nameAr, nameEn, nameTr);

    public void Rename(string nameAr, string nameEn, string nameTr)
    {
        NameAr = Guard.Required(nameAr, nameof(NameAr));
        NameEn = Guard.Required(nameEn, nameof(NameEn));
        NameTr = Guard.Required(nameTr, nameof(NameTr));
    }

    public void SetActive(bool active)
    {
        if (IsFounder && !active)
        {
            throw new DomainException("The founder's portfolio can't be closed.", "isActive");
        }

        IsActive = active;
    }
}
