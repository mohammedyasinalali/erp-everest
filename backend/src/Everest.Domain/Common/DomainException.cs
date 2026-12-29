namespace Everest.Domain.Common;

/// <summary>Thrown when an operation would break a business rule.</summary>
public class DomainException(string message, string? field = null) : Exception(message)
{
    /// <summary>The form field to correct, as the API names it (e.g. "passportNumber"), when it is one field.</summary>
    public string? Field { get; } = field;
}
