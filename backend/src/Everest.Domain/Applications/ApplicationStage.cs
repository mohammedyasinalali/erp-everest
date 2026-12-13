namespace Everest.Domain.Applications;

/// <summary>Where an application to a university stands.</summary>
public enum ApplicationStage
{
    /// <summary>تم التقديم: papers sent, waiting for admissions.</summary>
    Submitted,

    /// <summary>نقص أوراق: something is missing; the note says what.</summary>
    MissingPapers,

    /// <summary>قبول مبدئي: the university's offer letter is uploaded.</summary>
    PreliminaryAcceptance,

    /// <summary>دفع قيد المراجعة: a bank receipt is uploaded and waits for checking.</summary>
    PaymentUnderReview,

    /// <summary>قبول نهائي: the registration (تسجيل) exists from here on.</summary>
    FinalAcceptance,

    /// <summary>مكتمل: the student certificate (öğrenci belgesi) is uploaded.</summary>
    Completed,

    /// <summary>مرفوض من الجامعة.</summary>
    Rejected,

    /// <summary>ملغى, with a reason.</summary>
    Cancelled,
}

public enum VisaStatus
{
    NotStarted,
    NotRequired,
    Applied,
    Approved,
    Refused,
}

public enum IntakeTerm
{
    Fall,
    Spring,
    Summer,
}

public enum ApplicationFileKind
{
    PreliminaryAcceptance,
    PaymentReceipt,
    FinalAcceptance,
    StudentCertificate,
    Visa,
    Other,
}
