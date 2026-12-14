using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>The request is waiting for someone else's step of the chain.</summary>
public class LeaveReviewerException() : DomainException("This request is waiting for another step of the approval chain.");
