using System.Runtime.CompilerServices;

namespace Everest.Domain.Common;

internal static class Guard
{
    /// <param name="name">What it is called in the message.</param>
    /// <param name="field">The request's field; the domain's parameters are named like them.</param>
    public static string Required(string? value, string name, [CallerArgumentExpression(nameof(value))] string field = "")
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{name} is required.", field);
        }

        return value.Trim();
    }

    public static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
