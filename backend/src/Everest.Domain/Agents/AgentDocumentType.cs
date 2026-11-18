namespace Everest.Domain.Agents;

public enum AgentDocumentType
{
    /// <summary>عقد الوكالة</summary>
    AgencyContract,

    /// <summary>صورة الهوية</summary>
    IdentityDocument,

    /// <summary>سجل تجاري</summary>
    CommercialRegistration,

    /// <summary>معلومات الحساب البنكي — required before commissions can be paid.</summary>
    BankDetails,

    /// <summary>إيصال استلام (e.g. for a commission payout)</summary>
    PayoutReceipt,

    Other,
}
