namespace Everest.Domain.Students;

public enum CommissionStatus
{
    /// <summary>مستحقة — owed to the agent.</summary>
    Due,

    /// <summary>مدفوعة — paid out to the agent.</summary>
    Paid,

    /// <summary>بانتظار وثيقة الطالب — set, but not owed until the student certificate is uploaded.</summary>
    AwaitingCertificate,
}
