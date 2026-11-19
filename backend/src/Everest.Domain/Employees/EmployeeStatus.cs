namespace Everest.Domain.Employees;

public enum EmployeeStatus
{
    Active,

    /// <summary>No longer works for the company. Kept for history; never deleted.</summary>
    Left,
}
