namespace Everest.Domain.Employees;

/// <summary>
/// Who a pending leave request waits for (R09-01): the employee's manager, then the deputy, then the CEO.
/// Steps with nobody to ask are skipped when the request is made.
/// </summary>
public enum LeaveStep
{
    Manager,
    Deputy,
    Ceo,
}

/// <summary>The part someone plays when reviewing a request.</summary>
public enum LeaveReviewer
{
    /// <summary>The employee's direct manager.</summary>
    Manager,

    Deputy,

    /// <summary>The final say: approving at any step approves the request.</summary>
    Ceo,
}
