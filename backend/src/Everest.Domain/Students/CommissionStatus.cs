namespace Everest.Domain.Students;

/// <summary>
/// The agent's share of a registration (R05-01): the agent's account owner enters it, accounting approves it,
/// accounting asks for the payout and the CEO approves it.
/// </summary>
public enum CommissionStatus
{
    /// <summary>مستحقة — approved by accounting: owed to the agent, ready for a payout request.</summary>
    Due,

    /// <summary>مدفوعة — the CEO approved the payout.</summary>
    Paid,

    /// <summary>بانتظار وثيقة الطالب — approved, but not owed until the student certificate is uploaded.</summary>
    AwaitingCertificate,

    /// <summary>بانتظار اعتماد المحاسبة — entered (or changed) by the agent's account owner.</summary>
    Entered,

    /// <summary>طُلب صرفها — accounting asked for the payout; waiting for the CEO.</summary>
    PayoutRequested,
}
