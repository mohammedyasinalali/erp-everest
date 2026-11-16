using Everest.Domain.Common;

namespace Everest.Domain.Universities;

public class University : Entity
{
    public string Name { get; private set; } = null!;

    public string Country { get; private set; } = null!;

    public string? City { get; private set; }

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
}
