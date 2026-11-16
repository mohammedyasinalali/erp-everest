namespace Everest.Domain.Students;

/// <summary>Where an installment stands, as shown to staff and agents.</summary>
public enum InstallmentStatus
{
    /// <summary>قادم — not due yet and no receipt.</summary>
    Upcoming,

    /// <summary>ما انرفع — due date passed and no receipt uploaded.</summary>
    AwaitingReceipt,

    /// <summary>بانتظار التأكيد — a receipt is waiting for staff review.</summary>
    PendingReview,

    /// <summary>مرفوض — the last receipt was rejected; the agent must upload a new one.</summary>
    Rejected,

    /// <summary>مؤكَّد — a receipt was confirmed.</summary>
    Confirmed,
}
