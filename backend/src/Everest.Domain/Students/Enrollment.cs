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

    public Installment AddInstallment(Money amount, DateOnly dueOn)
    {
        var installment = new Installment(this, _installments.Count + 1, amount, dueOn);
        _installments.Add(installment);
        return installment;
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
