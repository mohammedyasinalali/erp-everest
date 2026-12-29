using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Domain.Students;

public class Student : Entity
{
    private readonly List<StudentResponsible> _responsibles = [];

    /// <summary>The first name and the surname together, as lists and letters show it.</summary>
    public string FullName { get; private set; } = null!;

    /// <summary>The given names, as in the passport.</summary>
    public string FirstName { get; private set; } = null!;

    /// <summary>The surname (الكنية). Null only for a name that came as a single word.</summary>
    public string? LastName { get; private set; }

    public string? Nationality { get; private set; }

    /// <summary>EVR-00123: given by the database when the student is first saved.</summary>
    public string Code { get; private set; } = null!;

    public string? PassportNumber { get; private set; }

    /// <summary>The country that issued the passport (ISO 3166 two-letter code, e.g. SY).</summary>
    public string? PassportCountry { get; private set; }

    /// <summary>The passport number without spaces, dashes or case: with the country, one person = one file.</summary>
    public string? PassportKey { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    /// <summary>
    /// The student's ID in the old Excel files (e.g. ST-1043). Links the old ST code to the new EVR code, so a
    /// file imported again doesn't make the student twice. Set once.
    /// </summary>
    public string? LegacyCode { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    public Gender? Gender { get; private set; }

    public string? FatherName { get; private set; }

    public string? MotherName { get; private set; }

    /// <summary>The degree they want to study: it decides which papers their file needs. Null for older files.</summary>
    public Degree? Degree { get; private set; }

    /// <summary>The agent who brought this student. Null for students who came directly.</summary>
    public Guid? AgentId { get; private set; }

    public Agent? Agent { get; private set; }

    /// <summary>
    /// The employee responsible for the student now, who sees them whatever their market: the sales consultant for one
    /// who came directly, or whoever the managers chose. Null when nobody was named.
    /// </summary>
    public Guid? ResponsibleId { get; private set; }

    /// <summary>Everyone who was responsible, with each one's time.</summary>
    public IReadOnlyCollection<StudentResponsible> Responsibles => _responsibles;

    private Student()
    {
    }

    /// <summary>A student whose name was written in one piece: an old file, an inquiry.</summary>
    public Student(string fullName, Agent? agent = null)
    {
        (FirstName, LastName) = PersonName.Split(Guard.Required(fullName, nameof(FullName)));
        FullName = LastName is null ? FirstName : $"{FirstName} {LastName}";
        AssignAgent(agent);
    }

    public Student(string firstName, string lastName, Agent? agent)
    {
        SetName(firstName, lastName);
        AssignAgent(agent);
    }

    public void SetName(string firstName, string lastName)
    {
        FirstName = Guard.Required(firstName, nameof(FirstName));
        LastName = Guard.Required(lastName, nameof(LastName));
        FullName = $"{FirstName} {LastName}";
    }

    public void UpdateDetails(string? nationality, string? phone, string? email, DateOnly? birthDate = null)
    {
        Nationality = Guard.Optional(nationality);
        Phone = Guard.Optional(phone);
        Email = Guard.Optional(email);
        BirthDate = birthDate;
    }

    /// <summary>What the universities' forms ask for beyond the contact details.</summary>
    public void SetApplicantDetails(Degree? degree, Gender? gender, string? fatherName, string? motherName)
    {
        Degree = degree;
        Gender = gender;
        FatherName = Guard.Optional(fatherName);
        MotherName = Guard.Optional(motherName);
    }

    /// <summary>Sets the passport and the country that issued it; both or neither.</summary>
    public void SetPassport(string? number, string? country)
    {
        number = Guard.Optional(number);
        country = Guard.Optional(country)?.ToUpperInvariant();
        if (number is null)
        {
            PassportNumber = null;
            PassportCountry = country is null ? null : Passports.CheckCountry(country);
            PassportKey = null;
            return;
        }

        if (country is null)
        {
            throw new DomainException("The passport's issuing country is required.", "passportCountry");
        }

        var key = Passports.Key(number);
        if (key.Length < 5)
        {
            throw new DomainException("The passport number looks too short.", "passportNumber");
        }

        PassportNumber = number;
        PassportCountry = Passports.CheckCountry(country);
        PassportKey = key;
    }

    /// <summary>Whether this changes a passport already on file (which needs an admissions review).</summary>
    public bool ChangesPassport(string? number, string? country)
    {
        if (PassportKey is null)
        {
            return false;
        }

        var key = Guard.Optional(number) is { } n ? Passports.Key(n) : null;
        return key != PassportKey
               || !string.Equals(Guard.Optional(country), PassportCountry, StringComparison.OrdinalIgnoreCase);
    }

    public void SetLegacyCode(string legacyCode)
    {
        legacyCode = Guard.Required(legacyCode, nameof(LegacyCode));
        if (LegacyCode is not null && LegacyCode != legacyCode)
        {
            throw new DomainException("This student is already linked to another code from the old files.");
        }

        LegacyCode = legacyCode;
    }

    /// <summary>An import only fills what is empty; it never replaces what is on file.</summary>
    public void FillBlanks(string? nationality, DateOnly? birthDate)
    {
        Nationality ??= Guard.Optional(nationality);
        BirthDate ??= birthDate;
    }

    public void AssignAgent(Agent? agent)
    {
        Agent = agent;
        AgentId = agent?.Id;
    }

    /// <summary>
    /// Gives the student to an employee, or to nobody. The caller loads <see cref="Responsibles"/> first, so that the
    /// time of whoever had them is closed.
    /// </summary>
    public void SetResponsible(Guid? userId, Guid setById, DateTimeOffset at)
    {
        if (userId == ResponsibleId)
        {
            return;
        }

        foreach (var open in _responsibles.Where(r => r.EndedAt is null))
        {
            open.End(at);
        }

        if (userId is { } id)
        {
            _responsibles.Add(new StudentResponsible(Id, id, setById, at));
        }

        ResponsibleId = userId;
    }
}
