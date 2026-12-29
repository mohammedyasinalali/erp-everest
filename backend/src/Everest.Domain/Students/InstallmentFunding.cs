using Everest.Domain.Common;

namespace Everest.Domain.Students;

/// <summary>
/// How one university installment is covered (owner spec R02-04): what the student put in, the approved cashback, and
/// Everest's advance (السلفة), kept apart. What is left is still owed to the university. The advance is the student's
/// debt to Everest, once, with its due date, the consultant answerable for it, and its agreement and guarantors when
/// needed. A student who put in 500, with 200 cashback and a 300 advance, on a 1500 installment owes Everest 300 and
/// the university 500.
/// </summary>
public class InstallmentFunding : Entity
{
    public const int MaxTextLength = 500;

    public Guid InstallmentId { get; private set; }

    public Guid EnrollmentId { get; private set; }

    public Guid StudentId { get; private set; }

    /// <summary>The installment's currency: every part is in it.</summary>
    public Currency Currency { get; private set; }

    /// <summary>What the student put in.</summary>
    public decimal StudentShare { get; private set; }

    public decimal Cashback { get; private set; }

    /// <summary>What Everest advanced (السلفة): the student owes it back.</summary>
    public decimal Advance { get; private set; }

    public DateOnly? AdvanceDueOn { get; private set; }

    /// <summary>The student's debt for the advance.</summary>
    public Guid? AdvanceObligationId { get; private set; }

    /// <summary>The consultant answerable for getting the advance back, alerted when it's late.</summary>
    public Guid? ResponsibleId { get; private set; }

    /// <summary>Who stands surety for the advance, when needed.</summary>
    public string? Guarantors { get; private set; }

    /// <summary>The signed advance agreement, when needed.</summary>
    public Guid? AgreementFileId { get; private set; }

    public string? Note { get; private set; }

    /// <summary>The last day the lateness of the advance was alerted, so it's alerted once a day at most.</summary>
    public DateOnly? AlertedOn { get; private set; }

    public Guid CreatedById { get; private set; }

    private InstallmentFunding()
    {
    }

    public InstallmentFunding(Installment installment, Guid studentId, decimal studentShare, decimal cashback, decimal advance,
        DateOnly? advanceDueOn, Guid? responsibleId, string? guarantors, string? note, Guid createdById)
    {
        InstallmentId = installment.Id;
        EnrollmentId = installment.EnrollmentId;
        StudentId = studentId;
        Currency = installment.Amount.Currency;
        CreatedById = createdById;
        Set(installment.Amount.Amount, studentShare, cashback, advance, advanceDueOn, responsibleId, guarantors, note);
    }

    /// <summary>What is still owed to the university once the student, the cashback and the advance are counted.</summary>
    public decimal UniversityRemaining(decimal installmentAmount) => installmentAmount - StudentShare - Cashback - Advance;

    public bool AdvanceLate(DateOnly today) => Advance > 0 && AdvanceDueOn is { } due && due < today;

    /// <summary>
    /// Changes what the student put in, the cashback and the rest. The advance can change only until the student owes
    /// it; after that a different advance means removing this split and entering it again.
    /// </summary>
    public void Update(decimal installmentAmount, decimal studentShare, decimal cashback, decimal advance, DateOnly? advanceDueOn,
        Guid? responsibleId, string? guarantors, string? note)
    {
        if (AdvanceObligationId is not null && (advance != Advance || advanceDueOn != AdvanceDueOn))
        {
            throw new DomainException("The student already owes this advance. Remove the split and enter it again to change it.", "advance");
        }

        Set(installmentAmount, studentShare, cashback, advance, advanceDueOn, responsibleId, guarantors, note);
    }

    /// <summary>Ties the advance to what the student owes for it.</summary>
    public void Owe(Guid obligationId)
    {
        if (Advance == 0)
        {
            throw new DomainException("There's no advance to owe.");
        }

        if (AdvanceObligationId is not null)
        {
            throw new DomainException("The student already owes this advance.");
        }

        AdvanceObligationId = obligationId;
    }

    public void AttachAgreement(Guid fileId) => AgreementFileId = fileId;

    /// <summary>Marks the advance's lateness alerted for <paramref name="today"/>; false when it already was.</summary>
    public bool MarkAlerted(DateOnly today)
    {
        if (AlertedOn == today)
        {
            return false;
        }

        AlertedOn = today;
        return true;
    }

    private void Set(decimal installmentAmount, decimal studentShare, decimal cashback, decimal advance, DateOnly? advanceDueOn,
        Guid? responsibleId, string? guarantors, string? note)
    {
        _ = new Money(studentShare, Currency);
        _ = new Money(cashback, Currency);
        _ = new Money(advance, Currency);
        if (advance > 0 && advanceDueOn is null)
        {
            throw new DomainException("An advance needs the day it's due back.", "advanceDueOn");
        }

        if (studentShare + cashback + advance > installmentAmount)
        {
            throw new DomainException("The parts add up to more than the installment.", "studentShare");
        }

        var guarantorsText = Text(guarantors, "The guarantors");
        var noteText = Text(note, "The note");
        StudentShare = studentShare;
        Cashback = cashback;
        Advance = advance;
        AdvanceDueOn = advance > 0 ? advanceDueOn : null;
        ResponsibleId = responsibleId;
        Guarantors = guarantorsText;
        Note = noteText;
    }

    private static string? Text(string? value, string name)
    {
        var text = Guard.Optional(value);
        if (text is { Length: > MaxTextLength })
        {
            throw new DomainException($"{name} is too long.");
        }

        return text;
    }
}
