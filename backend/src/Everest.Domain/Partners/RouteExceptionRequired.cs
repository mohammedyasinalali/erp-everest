using Everest.Domain.Common;

namespace Everest.Domain.Partners;

/// <summary>The student has paid: changing the route needs a written reason (R04-01).</summary>
public sealed class RouteExceptionRequired()
    : DomainException("The student has paid: changing the route is an exception. Write the reason.");
