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
        IOptions<GreetingOptions> options,
        [Description("Optional name to greet. Surrounding whitespace is trimmed; 1 to 100 characters, no control characters.")]
        string? name = null)
    {
        if (name is null)
        {
            return TypedResults.Ok(new GreetingResponse(options.Value.DefaultMessage));
        }

        var trimmed = name.Trim();
        var error = ValidateName(trimmed);
        if (error is not null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["name"] = [error],
            });
        }

        return TypedResults.Ok(new GreetingResponse($"Hello, {trimmed}!"));
    }

    private static string? ValidateName(string trimmed)
    {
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

        if (trimmed.Any(char.IsControl))
        {
            return "Name must not contain control characters.";
        }

        return null;
    }
}
