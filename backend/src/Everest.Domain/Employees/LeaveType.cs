namespace Everest.Domain.Employees;

public enum LeaveType
{
    /// <summary>سنوية — counts against the yearly allowance.</summary>
    Annual,

    /// <summary>مرضية</summary>
    Sick,

    /// <summary>بدون راتب</summary>
    Unpaid,

    Other,
}
