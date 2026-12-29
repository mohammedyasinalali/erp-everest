using System.Text;
using Everest.Domain.Common;

namespace Everest.Domain.Students;

public static class Passports
{
    /// <summary>"n 123-456 7" and "N1234567" are the same passport: letters and digits only, upper case.</summary>
    public static string Key(string number)
    {
        var key = new StringBuilder(number.Length);
        foreach (var c in number)
        {
            if (char.IsLetterOrDigit(c))
            {
                key.Append(char.ToUpperInvariant(c));
            }
        }

        return key.ToString();
    }

    /// <summary>An ISO 3166 two-letter country code, upper case.</summary>
    public static string CheckCountry(string country)
    {
        if (country.Length != 2 || !country.All(c => c is >= 'A' and <= 'Z'))
        {
            throw new DomainException("The issuing country must be a two-letter country code, e.g. SY.", "passportCountry");
        }

        return country;
    }
}
