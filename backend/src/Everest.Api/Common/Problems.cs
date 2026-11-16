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

    public static ValidationProblem Validation(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
