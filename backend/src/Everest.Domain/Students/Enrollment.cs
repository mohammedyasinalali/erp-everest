using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Domain.Students;

/// <summary>A student's registration at a university. Installments and the agent's commission hang off it.</summary>
public class Enrollment : Entity
{
    private readonly List<Installment> _installments = [];

    public Guid StudentId { get; private set; }

    public Student Student { get; private set; } = null!;

    public Guid UniversityId { get; private set; }

    public University University { get; private set; } = null!;

    public string? Program { get; private set; }

    public DateOnly EnrolledOn { get; private set; }

    public IReadOnlyCollection<Installment> Installments => _installments;

    public Commission? Commission { get; private set; }

    private Enrollment()
    {
    }

    public Enrollment(Student student, University university, DateOnly enrolledOn, string? program = null)
    {
        Student = student;
        StudentId = student.Id;
        University = university;
        UniversityId = university.Id;
        EnrolledOn = enrolledOn;
        Program = Guard.Optional(program);
    }

    public void Update(University university, DateOnly enrolledOn, string? program)
    {
        University = university;
        UniversityId = university.Id;
        EnrolledOn = enrolledOn;
        Program = Guard.Optional(program);
    }

    public Installment AddInstallment(Money amount, DateOnly dueOn)
    {
        var installment = new Installment(this, _installments.Count + 1, amount, dueOn);
        _installments.Add(installment);
        Renumber();
        return installment;
    }

    /// <summary>Changes an installment's amount or due date; not once a receipt is pending or confirmed.</summary>
    public void ChangeInstallment(Installment installment, Money amount, DateOnly dueOn)
    {
        EnsureOwn(installment);
        installment.Change(amount, dueOn);
        Renumber();
    }

    /// <summary>Removes an installment that has no receipts at all (rejected ones are history worth keeping).</summary>
    public void RemoveInstallment(Installment installment)
    {
        EnsureOwn(installment);
        if (installment.Receipts.Count > 0)
        {
            throw new DomainException("An installment with receipts can't be removed.");
        }

        _installments.Remove(installment);
        Renumber();
    }

    /// <summary>Whether the whole enrollment can be deleted: no receipts and no paid commission.</summary>
    public bool CanBeDeleted =>
        _installments.All(i => i.Receipts.Count == 0) && Commission?.Status != CommissionStatus.Paid;

    /// <summary>Removes the commission while it's still due (e.g. it was entered by mistake).</summary>
    public void ClearCommission()
    {
        if (Commission?.Status == CommissionStatus.Paid)
        {
            throw new DomainException("A paid commission cannot be removed.");
        }

        Commission = null;
    }

    /// <summary>Installments are numbered 1, 2, 3… in due-date order.</summary>
    private void Renumber()
    {
        var number = 1;
        foreach (var installment in _installments.OrderBy(i => i.DueOn).ThenBy(i => i.Number))
        {
            installment.Number = number++;
        }
    }

    private void EnsureOwn(Installment installment)
    {
        if (!_installments.Contains(installment))
        {
            throw new DomainException("The installment belongs to another enrollment.");
        }
    }

    /// <summary>
    /// Records the commission owed to the student's agent for this enrollment.
    /// The amount is set by staff; there is no automatic calculation yet.
    /// </summary>
    public Commission SetCommission(Money amount)
    {
        if (Student.AgentId is null)
        {
            throw new DomainException("Student has no agent, so no commission is owed.");
        }

        if (Commission is not null)
        {
            Commission.ChangeAmount(amount);
            return Commission;
        }

        Commission = new Commission(this, Student.AgentId.Value, amount);
        return Commission;
    }
}
