using System.ComponentModel;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace HelloApi;

public static class HelloEndpoints
{
    public const int MaxNameLength = 100;

    private static readonly StatusResponse s_status = new("ok", "HelloApi", ".NET");

    public static IEndpointRouteBuilder MapHelloEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/", GetStatus)
            .WithName("GetStatus")
            .WithTags("Status")
            .WithSummary("Get API information")
            .WithDescription("Returns basic information about the API. This is not a health probe.");

        app.MapGet("/api/hello", GetGreeting)
            .WithName("GetGreeting")
            .WithTags("Greeting")
            .WithSummary("Get a greeting")
            .WithDescription(
                "Returns the configured default greeting, or a personalised greeting when a name is supplied.");

        return app;
    }

    internal static Ok<StatusResponse> GetStatus() => TypedResults.Ok(s_status);

    internal static Results<Ok<GreetingResponse>, ValidationProblem> GetGreeting(
        HttpRequest request,
        IOptions<GreetingOptions> options,
        [Description("Optional name to greet, supplied once. Must not contain control or bidirectional formatting characters. Surrounding whitespace is trimmed; the result must be 1 to 100 characters.")]
        string? name = null)
    {
        if (name is null)
        {
            return TypedResults.Ok(new GreetingResponse(options.Value.DefaultMessage));
        }

        // Minimal API binding joins repeated values with commas, so check the raw query.
        var error = request.Query["name"].Count > 1
            ? "Name must be supplied only once."
            : ValidateName(name);

        if (error is not null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["name"] = [error],
            });
        }

        return TypedResults.Ok(new GreetingResponse($"Hello, {name.Trim()}!"));
    }

    private static string? ValidateName(string name)
    {
        // Check the untrimmed value so that control characters such as a trailing
        // newline are rejected rather than silently trimmed away.
        if (name.Any(c => char.IsControl(c) || IsBidiControl(c)))
        {
            return "Name must not contain control or bidirectional formatting characters.";
        }

        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return "Name must not be empty or whitespace.";
        }

        // Count Unicode scalar values so names outside the Basic Multilingual Plane
        // are not penalised for using surrogate pairs.
        if (trimmed.EnumerateRunes().Count() > MaxNameLength)
        {
            return $"Name must be {MaxNameLength} characters or fewer.";
        }

        return null;
    }

    // Unicode Bidi_Control characters. They can reorder how surrounding text is
    // displayed, so they are not accepted in a value that is echoed back.
    private static bool IsBidiControl(char c) =>
        c is '؜' or '‎' or '‏'
            or (>= '‪' and <= '‮')
            or (>= '⁦' and <= '⁩');
}
