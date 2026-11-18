namespace Everest.Infrastructure.Identity;

/// <summary>The roles a user can have. A user has exactly one.</summary>
public static class Roles
{
    /// <summary>Company management (CEO). Everything, including managing users.</summary>
    public const string Admin = "Admin";

    /// <summary>Company employees who work with agents, students and documents.</summary>
    public const string Staff = "Staff";

    /// <summary>External agents. They only see their own students, installments and commissions.</summary>
    public const string Agent = "Agent";

    public static readonly IReadOnlyList<string> All = [Admin, Staff, Agent];
}
