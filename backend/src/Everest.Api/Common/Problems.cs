using Everest.Domain.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Everest.Api.Common;

internal static class Problems
{
    /// <summary>409 with a machine-readable code, e.g. when a receipt was already reviewed.</summary>
    public static ProblemHttpResult Conflict(string code, string title) =>
        TypedResults.Problem(
            title: title,
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>409 with a code and more machine-readable details.</summary>
    public static ProblemHttpResult Conflict(string code, string title, Dictionary<string, object?> details)
    {
        details["code"] = code;
        return TypedResults.Problem(title: title, statusCode: StatusCodes.Status409Conflict, extensions: details);
    }

    /// <summary>403 with a code, for "you may not do this one" (as opposed to the whole route being off limits).</summary>
    public static ProblemHttpResult Forbidden(string code, string title) =>
        TypedResults.Problem(
            title: title,
            statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    public static ValidationProblem Validation(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>A business rule was broken: names the field the rule is about, or else the given one.</summary>
    public static ValidationProblem Validation(string field, DomainException broken) => Validation(broken.Field ?? field, broken.Message);
}
