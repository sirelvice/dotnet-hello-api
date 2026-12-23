using System.Diagnostics;
using System.Text.Json;
using HelloApi;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.Options;

// Always use W3C trace context IDs. Without this, an incoming traceparent that is
// not a version 00 W3C ID (or a legacy Request-Id header) makes the request's
// activity use the hierarchical ID format, which embeds the client's value. That
// value would then appear in the traceresponse header, Problem Details and logs.
Activity.ForceDefaultIdFormat = true;

// Exit with code 1 and a short message on standard error if the host cannot be
// created (for example, appsettings.json is malformed) or fails to start or run
// (for example, invalid options or a port in use). The message is written even
// when logging is filtered or not yet configured. It names the cause when it is
// a known one, and lists the exception types, but never exception messages or
// stack traces, because messages can contain configuration values. When logging
// is enabled, the host also logs the full exception. Without this, the runtime aborts the process: exit code 134
// (SIGABRT), or 139 (SIGSEGV) when the app runs as PID 1 in a container.
// HostAbortedException is how build-time tools stop the app after creating the
// host, so it is not treated as a failure.
WebApplication app;
try
{
    app = CreateApp(args);
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    return Fail("could not start: the host could not be created", exception);
}

try
{
    app.Run();
}
catch (Exception exception)
{
    return Fail("stopped: the host failed to start or run", exception);
}

return 0;

static WebApplication CreateApp(string[] args)
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Services.AddOptions<GreetingOptions>()
        .Bind(builder.Configuration.GetSection(GreetingOptions.SectionName))
        .ValidateDataAnnotations()
        .ValidateOnStart();

    builder.Services.AddProblemDetails();
    builder.Services.AddOpenApi();
    builder.Services.AddHealthChecks();

    // One log entry per request. The path is logged without its query string, so
    // values such as personalised names are never written to the logs.
    builder.Services.AddHttpLogging(options =>
    {
        options.LoggingFields = HttpLoggingFields.RequestMethod
            | HttpLoggingFields.RequestPath
            | HttpLoggingFields.ResponseStatusCode
            | HttpLoggingFields.Duration;
        options.CombineLogs = true;
    });

    var app = builder.Build();

    // Return the request's activity ID in a traceresponse header, in the W3C traceparent
    // format. This header name is not part of a W3C Recommendation; see the API
    // reference. The value matches the traceId in Problem Details responses, and its
    // trace ID matches the TraceId in log scopes. The header is added when the response
    // starts, so error responses include it too.
    app.Use((context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            if (context.Features.Get<IHttpActivityFeature>()?.Activity.Id is { } traceId)
            {
                context.Response.Headers["traceresponse"] = traceId;
            }

            return Task.CompletedTask;
        });
        return next(context);
    });

    app.UseHttpLogging();

    // Unhandled exceptions and empty error responses (404, 405 and so on) are
    // returned as RFC 9457 Problem Details without exception details, when the
    // client's Accept header allows JSON. Otherwise the framework's plain-text
    // or empty response is used.
    app.UseExceptionHandler();
    app.UseStatusCodePages();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "HelloApi v1"));
    }

    app.MapHelloEndpoints();

    // Liveness runs no checks: a response means the process is up. Readiness runs
    // checks tagged "ready". The app has no dependencies yet, so there are none and
    // both endpoints return the same result. Probe requests are not request-logged.
    app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
        .WithHttpLogging(HttpLoggingFields.None);
    app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") })
        .WithHttpLogging(HttpLoggingFields.None);

    return app;
}

static int Fail(string reason, Exception exception)
{
    var types = new List<string>();
    for (var current = exception; current is not null; current = current.InnerException)
    {
        types.Add(current.GetType().FullName ?? current.GetType().Name);
    }

    Console.Error.WriteLine($"HelloApi {reason}.");
    Console.Error.WriteLine($"  Cause: {DescribeCause(exception)}");
    Console.Error.WriteLine($"  Exception types: {string.Join(" -> ", types)}");
    return 1;
}

// A fixed description for known start-up failures. The text never includes
// values from the exception, so it cannot repeat configuration values.
static string DescribeCause(Exception exception)
{
    for (var current = exception; current is not null; current = current.InnerException)
    {
        switch (current)
        {
            case OptionsValidationException validation:
                return $"the {validation.OptionsType.Name} settings are invalid.";
            case AddressInUseException:
                return "the HTTP port is already in use.";
            case JsonException:
                return "a JSON configuration file, such as appsettings.json, is not valid JSON.";
        }
    }

    return "not recognised. Exception messages are not shown here because they can contain configuration values.";
}
