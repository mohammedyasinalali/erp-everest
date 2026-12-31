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

    /// <summary>
    /// The employee whose book the profit counts in: the account owner, at the first confirmed payment, of the agent
    /// the registration came through (R03-04). Fixed once set, so a later transfer doesn't move the student.
    /// </summary>
    public Guid? CreditedOwnerId { get; private set; }

    public DateTimeOffset? CreditedAt { get; private set; }

    public const int MaxCancelReasonLength = 500;

    /// <summary>
    /// When the application that made it was cancelled (R01-04). The registration is kept with everything on it, and
    /// from then on it counts nowhere and nothing on it changes.
    /// </summary>
    public DateTimeOffset? CancelledAt { get; private set; }

    public Guid? CancelledById { get; private set; }

    public string? CancelReason { get; private set; }

    public bool IsCancelled => CancelledAt is not null;

    /// <summary>The documented cancellation (R01-04): who, when and why. Nothing is removed.</summary>
    public void Cancel(string reason, Guid? byUserId, DateTimeOffset at)
    {
        EnsureStanding();
        CancelReason = Guard.Required(reason, "reason");
        CancelledById = byUserId;
        CancelledAt = at;
    }

    private void EnsureStanding()
    {
        if (IsCancelled)
        {
            throw new DomainException("This registration was cancelled: it is kept as it was.");
        }
    }

    /// <summary>Records the owner at the first qualifying payment; does nothing after that.</summary>
    public void CreditOwnerOnce(Guid? ownerId, DateTimeOffset at)
    {
        if (CreditedAt is not null || ownerId is null)
        {
            return;
        }

        CreditedOwnerId = ownerId;
        CreditedAt = at;
    }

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
        EnsureStanding();
        University = university;
        UniversityId = university.Id;
        EnrolledOn = enrolledOn;
        Program = Guard.Optional(program);
    }

    public Installment AddInstallment(Money amount, DateOnly dueOn)
    {
        EnsureStanding();
        var installment = new Installment(this, _installments.Count + 1, amount, dueOn);
        _installments.Add(installment);
        Renumber();
        return installment;
    }

    /// <summary>Changes an installment's amount or due date; not once a receipt is pending or confirmed.</summary>
    public void ChangeInstallment(Installment installment, Money amount, DateOnly dueOn)
    {
        EnsureStanding();
        EnsureOwn(installment);
        installment.Change(amount, dueOn);
        Renumber();
    }

    /// <summary>Removes an installment that has no receipts at all (rejected ones are history worth keeping).</summary>
    public void RemoveInstallment(Installment installment)
    {
        EnsureStanding();
        EnsureOwn(installment);
        if (installment.Receipts.Count > 0)
        {
            throw new DomainException("An installment with receipts can't be removed.");
        }

        _installments.Remove(installment);
        Renumber();
    }

    /// <summary>Whether the whole enrollment can be deleted: no receipts and no paid commission. A cancelled one is kept.</summary>
    public bool CanBeDeleted =>
        !IsCancelled && _installments.All(i => i.Receipts.Count == 0) && Commission?.Status is not (CommissionStatus.Paid or CommissionStatus.PayoutRequested)
        && Commission?.Settled is not > 0;

    /// <summary>Removes the commission while it's still due (e.g. it was entered by mistake).</summary>
    public void ClearCommission()
    {
        if (Commission?.Status is CommissionStatus.Paid or CommissionStatus.PayoutRequested)
        {
            throw new DomainException("A paid commission cannot be removed.");
        }

        Commission?.EnsureUntouched();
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
    /// <param name="awaitingCertificate">
    /// True while the registration's application has no student certificate yet: the commission is
    /// recorded but isn't owed until then.
    /// </param>
    public Commission SetCommission(Money amount, bool awaitingCertificate = false)
    {
        EnsureStanding();
        if (Student.AgentId is null)
        {
            throw new DomainException("Student has no agent, so no commission is owed.");
        }

        if (Commission is not null)
        {
            Commission.ChangeAmount(amount);
            return Commission;
        }

        Commission = new Commission(this, Student.AgentId.Value, amount, awaitingCertificate);
        return Commission;
    }

    /// <summary>
    /// The agent's account owner enters (or corrects) the agent's share: it waits for accounting (R05-01). A new share
    /// is for <paramref name="agentId"/>, the agent this registration came through, who isn't always the student's
    /// agent: a settled source dispute may have given the application to another (R03-03). A share already recorded
    /// stays with the agent it was recorded for.
    /// </summary>
    public Commission EnterShare(Guid? agentId, Money amount, Guid byUserId, DateTimeOffset at)
    {
        EnsureStanding();
        if (Commission is not null)
        {
            Commission.Enter(amount, byUserId, at);
            return Commission;
        }

        if (agentId is not { } agent)
        {
            throw new DomainException("No agent brought this registration, so no commission is owed.");
        }

        Commission = new Commission(this, agent, amount, byUserId, at);
        return Commission;
    }
}
