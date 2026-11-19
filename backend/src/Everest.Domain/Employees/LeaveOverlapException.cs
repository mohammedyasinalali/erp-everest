using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>The dates clash with another pending or approved leave request of the same person.</summary>
public class LeaveOverlapException() : DomainException("These dates overlap another leave request.");
