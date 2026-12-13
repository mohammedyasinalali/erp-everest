using System.Text.Json;
using System.Text.Json.Serialization;

namespace Everest.Api.Common;

/// <summary>
/// Input every endpoint refuses with a 400, so crafted requests never reach the database as a 500 or odd data:
/// enum values that aren't defined (e.g. currency "7" in a form) and NUL characters, which PostgreSQL text can't hold.
/// JSON bodies are covered by the serializer (<see cref="Json"/>), the rest by <see cref="Filter"/>.
/// </summary>
internal static class InputChecks
{
    private const string NulMessage = "Text can't contain NUL characters.";

    /// <summary>Serializer settings for every request and response.</summary>
    public static void Json(JsonSerializerOptions options)
    {
        // Enum names only: a number like 99 isn't a department.
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        options.Converters.Add(new NoNulString());
    }

    /// <summary>Checks bound arguments (route, query and form values) and the raw query and form fields.</summary>
    public static async ValueTask<object?> Filter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        foreach (var argument in context.Arguments)
        {
            if (Invalid(argument) is { } problem)
            {
                return Problems.Validation("input", problem);
            }
        }

        var request = context.HttpContext.Request;
        if (request.Query.Any(q => q.Value.Any(HasNul)))
        {
            return Problems.Validation("input", NulMessage);
        }

        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync();
            if (form.Any(f => f.Value.Any(HasNul)))
            {
                return Problems.Validation("input", NulMessage);
            }
        }

        return await next(context);
    }

    private static string? Invalid(object? argument) => argument switch
    {
        Enum value when !Enum.IsDefined(value.GetType(), value) => $"{value} is not a valid {value.GetType().Name}.",
        string text when HasNul(text) => NulMessage,
        System.Collections.IEnumerable items and not string => items.Cast<object?>().Select(Invalid).FirstOrDefault(p => p is not null),
        _ => null,
    };

    private static bool HasNul(string? text) => text?.Contains('\0') == true;

    private sealed class NoNulString : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.GetString();
            return HasNul(text) ? throw new JsonException(NulMessage) : text;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }
}
