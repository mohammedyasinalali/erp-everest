using System.Text.RegularExpressions;

namespace Everest.Domain.Students;

/// <summary>
/// A name written in one piece (the old files, inquiries), split as the passport has it: the last word is the surname,
/// with the particle before it when there is one (عبد الله, Al Ali). The whole name reads the same either way.
/// </summary>
public static partial class PersonName
{
    /// <summary>Words that belong to the one after them. The migration that split the names on file used the same list.</summary>
    public const string Particles = "al|el|abu|abou|bin|ben|ibn|abd|abdul|آل|ال|أبو|ابو|بن|ابن|عبد";

    [GeneratedRegex(@"^(.*?\S)\s+((?:(?:" + Particles + @")\s+)*\S+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Parts();

    /// <summary>The surname is null for a name of a single word.</summary>
    public static (string First, string? Last) Split(string fullName)
    {
        fullName = string.Join(' ', fullName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var match = Parts().Match(fullName);
        return match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : (fullName, null);
    }
}
