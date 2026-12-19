using Everest.Domain.Common;

namespace Everest.Domain.Employees;

public enum AssetKind
{
    /// <summary>A laptop, a phone, a SIM card…</summary>
    Device,

    /// <summary>A login outside this system: the company e-mail, a university portal, a bank…</summary>
    Account,

    /// <summary>An office or safe key, an access card.</summary>
    Key,
    Other,
}

/// <summary>
/// Something of the company an employee holds (owner spec R09-04): a device, an outside account, a key. It stays on
/// record after it's given back, with the day.
/// </summary>
public class EmployeeAsset : Entity
{
    public const int MaxNameLength = 200;
    public const int MaxNoteLength = 500;

    private EmployeeAsset()
    {
    }

    public EmployeeAsset(Guid employeeId, AssetKind kind, string? name, string? identifier, DateOnly givenOn, string? note, Guid createdById)
    {
        EmployeeId = employeeId;
        GivenOn = givenOn;
        CreatedById = createdById;
        Set(kind, name, identifier, note);
    }

    public Guid EmployeeId { get; private set; }

    public AssetKind Kind { get; private set; }

    public string Name { get; private set; } = null!;

    /// <summary>A serial number, a user name, a key number: what tells it apart. Never a password.</summary>
    public string? Identifier { get; private set; }

    public DateOnly GivenOn { get; private set; }

    public DateOnly? ReturnedOn { get; private set; }

    /// <summary>How it was settled when it couldn't simply be handed back (lost, account closed…).</summary>
    public string? ReturnNote { get; private set; }

    public Guid? ReturnedToId { get; private set; }

    public string? Note { get; private set; }

    public Guid CreatedById { get; private set; }

    public bool IsHeld => ReturnedOn is null;

    public void Update(AssetKind kind, string? name, string? identifier, string? note)
    {
        if (!IsHeld)
        {
            throw new DomainException("It was already given back.");
        }

        Set(kind, name, identifier, note);
    }

    /// <summary>Given back, or settled another way with a note (an outside account closed, a lost key replaced).</summary>
    public void Return(DateOnly on, string? note, Guid toId)
    {
        if (!IsHeld)
        {
            throw new DomainException("It was already given back.");
        }

        if (on < GivenOn)
        {
            throw new DomainException("It can't be given back before it was handed over.");
        }

        ReturnedOn = on;
        ReturnNote = Text(note, MaxNoteLength, "The note");
        ReturnedToId = toId;
    }

    private void Set(AssetKind kind, string? name, string? identifier, string? note)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new DomainException("Choose what kind of thing it is.");
        }

        var cleanName = Text(Guard.Required(name, "The name"), MaxNameLength, "The name")!;
        var cleanIdentifier = Text(identifier, MaxNameLength, "The identifier");
        var cleanNote = Text(note, MaxNoteLength, "The note");
        (Kind, Name, Identifier, Note) = (kind, cleanName, cleanIdentifier, cleanNote);
    }

    private static string? Text(string? value, int max, string name)
    {
        var text = Guard.Optional(value);
        return text is not null && text.Length > max ? throw new DomainException($"{name} is too long.") : text;
    }
}
