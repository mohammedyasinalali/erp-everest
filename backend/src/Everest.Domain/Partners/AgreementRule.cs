using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Domain.Partners;

/// <summary>
/// The commission an agreement gives on some of its students (R04-02): by nationality, degree, faculty, language and
/// semester, and on a company's agreement by university. An empty list doesn't narrow it. Rules are tried in order and
/// the first that fits decides.
/// </summary>
/// <param name="Nationalities">Two-letter codes of the passport's country.</param>
/// <param name="Universities">
/// On a company's agreement: the universities this rule is for, of those the version covers, so one company can pay a
/// different commission at each. Empty, or missing on a rule written before this, means all of them.
/// </param>
public sealed record AgreementRule(
    List<string> Nationalities,
    List<Degree> Degrees,
    List<string> Faculties,
    List<StudyLanguage> Languages,
    List<IntakeTerm> Terms,
    RateKind RateKind,
    decimal Rate,
    List<Guid>? Universities = null)
{
    public bool Fits(AgreementSubject subject) =>
        (Nationalities.Count == 0 || Has(Nationalities, subject.Nationality))
        && (Degrees.Count == 0 || Degrees.Contains(subject.Degree))
        && (Faculties.Count == 0 || Has(Faculties, subject.Faculty))
        && (Languages.Count == 0 || Languages.Contains(subject.Language))
        && (Terms.Count == 0 || Terms.Contains(subject.Term))
        && (Universities is not { Count: > 0 } || Universities.Contains(subject.UniversityId));

    /// <summary>The same rule with its lists cleaned; refused when a value makes no sense.</summary>
    internal AgreementRule Checked(int index)
    {
        var nationalities = (Nationalities ?? []).Select(n => (n ?? "").Trim().ToUpperInvariant()).Distinct().ToList();
        if (nationalities.Any(n => n.Length != 2 || !n.All(char.IsAsciiLetterUpper)))
        {
            throw new DomainException("A nationality is the two-letter code of the passport's country.", $"rules[{index}].nationalities");
        }

        var faculties = (Faculties ?? []).Select(f => (f ?? "").Trim()).Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (faculties.Any(f => f.Length > 200))
        {
            throw new DomainException("The faculty's name is too long.", $"rules[{index}].faculties");
        }

        return this with
        {
            Nationalities = nationalities,
            Degrees = (Degrees ?? []).Distinct().ToList(),
            Faculties = faculties,
            Languages = (Languages ?? []).Distinct().ToList(),
            Terms = (Terms ?? []).Distinct().ToList(),
            Universities = (Universities ?? []).Distinct().ToList(),
        };
    }

    private static bool Has(List<string> list, string? value) =>
        value is not null && list.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}

/// <summary>What an agreement's rules look at in one application.</summary>
public sealed record AgreementSubject(
    string? Nationality, Degree Degree, string? Faculty, StudyLanguage Language, IntakeTerm Term, Guid UniversityId)
{
    /// <summary>Its student and program must be loaded. The nationality is the passport's: written once, as a code.</summary>
    public static AgreementSubject Of(StudentApplication application) => new(
        application.Student.PassportCountry, application.Program.Degree, application.Program.Faculty,
        application.Program.Language, application.IntakeTerm, application.UniversityId);
}
