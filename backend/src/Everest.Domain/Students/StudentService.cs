using Everest.Domain.Common;

namespace Everest.Domain.Students;

/// <summary>What the follow-up team does for a student after the sale (R02-03).</summary>
public enum ServiceKind
{
    Visa,
    Flight,
    Translation,
    Residence,

    /// <summary>التثبيت: confirming the registration with the university.</summary>
    Confirmation,

    /// <summary>خدمة طالب الدراسة: help during the studies.</summary>
    StudyService,

    Other,
}

public enum ServiceStatus
{
    Open,
    InProgress,
    Done,
    Cancelled,
}

/// <summary>
/// One service for a student (owner spec R02-03): visa, flight, translation, residence, confirmation or help during
/// the studies, with who follows it, what it cost the company and what the student pays. A free service keeps its
/// cost, which lowers the student's profitability, and creates no debt on the student (a free translation that cost
/// 20 lowers it by 20). A charged one is owed by the student, once.
/// </summary>
public class StudentService : Entity
{
    public const int MaxTextLength = 500;

    public Guid StudentId { get; private set; }

    /// <summary>The registration it's for. Without one it counts against the student's first registration in a period.</summary>
    public Guid? EnrollmentId { get; private set; }

    public ServiceKind Kind { get; private set; }

    public ServiceStatus Status { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Who follows it.</summary>
    public Guid? AssignedToId { get; private set; }

    public DateOnly? DueOn { get; private set; }

    public DateOnly? DoneOn { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>What it cost the company.</summary>
    public decimal Cost { get; private set; }

    /// <summary>What the student pays for it. Zero for a free service.</summary>
    public decimal Price { get; private set; }

    /// <summary>What the student owes for it, when charged.</summary>
    public Guid? ObligationId { get; private set; }

    public string? Note { get; private set; }

    public Guid CreatedById { get; private set; }

    private StudentService()
    {
    }

    public StudentService(Guid studentId, Guid? enrollmentId, ServiceKind kind, string? description, Guid? assignedToId, DateOnly? dueOn,
        Currency currency, decimal cost, decimal price, string? note, Guid createdById)
    {
        StudentId = studentId;
        EnrollmentId = enrollmentId;
        Kind = kind;
        CreatedById = createdById;
        Status = ServiceStatus.Open;
        Set(description, assignedToId, dueOn, currency, cost, price, note);
    }

    public bool IsFree => Price == 0;

    /// <summary>What it takes off the student's profitability: its cost less what the student pays (R02-03).</summary>
    public decimal Net => Status == ServiceStatus.Cancelled ? 0 : Cost - Price;

    /// <summary>
    /// Changes it. The price is fixed once the student owes it: a different price is a new charge, never a silent edit
    /// of a debt.
    /// </summary>
    public void Update(string? description, Guid? assignedToId, DateOnly? dueOn, Currency currency, decimal cost, decimal price, string? note)
    {
        if (Status == ServiceStatus.Cancelled)
        {
            throw new DomainException("The service was cancelled.");
        }

        if (ObligationId is not null && (price != Price || currency != Currency))
        {
            throw new DomainException("The student already owes this price. Cancel the service and enter it again to change it.", "price");
        }

        Set(description, assignedToId, dueOn, currency, cost, price, note);
    }

    private void Set(string? description, Guid? assignedToId, DateOnly? dueOn, Currency currency, decimal cost, decimal price, string? note)
    {
        _ = new Money(cost, currency);
        _ = new Money(price, currency);
        if (cost < 0 || price < 0)
        {
            throw new DomainException("The cost and the price can't be negative.");
        }

        Description = Text(description, "The description");
        Note = Text(note, "The note");
        AssignedToId = assignedToId;
        DueOn = dueOn;
        Currency = currency;
        Cost = cost;
        Price = price;
    }

    public void Move(ServiceStatus status, DateOnly today)
    {
        if (Status == ServiceStatus.Cancelled)
        {
            throw new DomainException("The service was cancelled.");
        }

        if (status == ServiceStatus.Cancelled)
        {
            throw new DomainException("Cancel it with its reason.");
        }

        Status = status;
        DoneOn = status == ServiceStatus.Done ? DoneOn ?? today : null;
    }

    /// <summary>Ties it to what the student owes for it.</summary>
    public void Owe(Guid obligationId)
    {
        if (IsFree)
        {
            throw new DomainException("A free service creates no debt on the student.");
        }

        if (ObligationId is not null)
        {
            throw new DomainException("The student already owes this service.");
        }

        ObligationId = obligationId;
    }

    public void Cancel(string? reason)
    {
        if (Status == ServiceStatus.Cancelled)
        {
            throw new DomainException("The service is already cancelled.", "service");
        }

        var why = Guard.Required(reason, "The reason");
        Note = Text(Note is null ? why : $"{Note} · {why}", "The note");
        Status = ServiceStatus.Cancelled;
    }

    internal static string? Text(string? value, string name)
    {
        var text = Guard.Optional(value);
        if (text is { Length: > MaxTextLength })
        {
            throw new DomainException($"{name} is too long.");
        }

        return text;
    }
}

/// <summary>
/// An original document the company holds for a student (عهدة الوثائق, R02-03): what it is, who holds it, and when it
/// is due back and was given back.
/// </summary>
public class DocumentCustody : Entity
{
    public Guid StudentId { get; private set; }

    public string Item { get; private set; } = null!;

    public DateOnly ReceivedOn { get; private set; }

    public Guid? HeldById { get; private set; }

    public DateOnly? ReturnDue { get; private set; }

    public DateOnly? ReturnedOn { get; private set; }

    public string? Note { get; private set; }

    private DocumentCustody()
    {
    }

    public DocumentCustody(Guid studentId, string? item, DateOnly receivedOn, Guid? heldById, DateOnly? returnDue, string? note)
    {
        StudentId = studentId;
        Item = Guard.Required(item, "The document");
        if (Item.Length > StudentService.MaxTextLength)
        {
            throw new DomainException("The document's name is too long.");
        }

        ReceivedOn = receivedOn;
        HeldById = heldById;
        SetReturnDue(returnDue);
        Note = StudentService.Text(note, "The note");
    }

    public bool Held => ReturnedOn is null;

    public bool Overdue(DateOnly today) => Held && ReturnDue is { } due && due < today;

    public void Update(Guid? heldById, DateOnly? returnDue, string? note)
    {
        HeldById = heldById;
        SetReturnDue(returnDue);
        Note = StudentService.Text(note, "The note");
    }

    public void GiveBack(DateOnly on)
    {
        if (ReturnedOn is not null)
        {
            throw new DomainException("It was already given back.", "document");
        }

        if (on < ReceivedOn)
        {
            throw new DomainException("It can't be given back before it was received.");
        }

        ReturnedOn = on;
    }

    private void SetReturnDue(DateOnly? returnDue)
    {
        if (returnDue is { } due && due < ReceivedOn)
        {
            throw new DomainException("It can't be due back before it was received.", "returnDue");
        }

        ReturnDue = returnDue;
    }
}
