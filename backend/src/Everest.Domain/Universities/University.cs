using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Universities;

public class University : Entity
{
    public string Name { get; private set; } = null!;

    public string Country { get; private set; } = null!;

    public string? City { get; private set; }

    /// <summary>Logo shown on the fee PDFs; null for none.</summary>
    public Guid? LogoFileId { get; private set; }

    /// <summary>
    /// How many days the university protects the first source that sent a student's eligible papers (R03-03). Null
    /// when it sets no limit.
    /// </summary>
    public int? ProtectionDays { get; private set; }

    public void SetLogo(StoredFile? file) => LogoFileId = file?.Id;

    public void SetProtection(int? days)
    {
        if (days is < 1 or > 3650)
        {
            throw new DomainException("The protection lasts between 1 and 3650 days.");
        }

        ProtectionDays = days;
    }

    private University()
    {
    }

    public University(string name, string country, string? city = null)
    {
        Rename(name);
        Country = Guard.Required(country, nameof(Country));
        City = Guard.Optional(city);
    }

    public void Rename(string name) => Name = Guard.Required(name, nameof(Name));

    public void Update(string name, string country, string? city)
    {
        Rename(name);
        Country = Guard.Required(country, nameof(Country));
        City = Guard.Optional(city);
    }
}
