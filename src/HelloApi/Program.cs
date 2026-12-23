using HelloApi;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpLogging;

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

// Return the request's W3C trace context ID in a traceresponse header. It matches
// the TraceId in log scopes and the traceId in Problem Details responses. The
// header is added when the response starts, so error responses include it too.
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
// returned as RFC 9457 Problem Details without exception details.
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

try
{
    app.Run();
}
catch (Exception)
{
    // The host has already logged the failure, for example invalid configuration at
    // start-up. Exit with code 1 rather than letting the runtime abort the process.
    // An abort ends with SIGABRT (exit code 134), or with SIGSEGV (exit code 139)
    // when the app runs as PID 1 in a container.
    return 1;
}

return 0;
