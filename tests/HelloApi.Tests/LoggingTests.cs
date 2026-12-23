using System.Net;
using HelloApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HelloApi.Tests;

/// <summary>Request logging and log privacy, added in PR 3.</summary>
public sealed class LoggingTests(HelloApiFactory factory) : IClassFixture<HelloApiFactory>
{
    private const string HttpLoggingCategory = "Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware";
    private const string PrivateName = "Pemberton-Okonkwo";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient CreateClient(
        LogCollector logs, string environment = "Production", Action<IServiceCollection>? services = null) =>
        factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                if (services is not null)
                {
                    builder.ConfigureServices(services);
                }
            })
            .CreateClient();

    private static LogEntry RequestLog(LogCollector logs, string path) =>
        Assert.Single(logs.Entries, e => e.Category == HttpLoggingCategory && e.State.GetValueOrDefault("Path") == path);

    [Fact]
    public async Task Each_request_is_logged_once_with_method_path_status_duration_and_trace_id()
    {
        var logs = new LogCollector();
        using var client = CreateClient(logs);

        var response = await client.GetAsync("/api/hello", Ct);
        var traceresponse = Assert.Single(response.Headers.GetValues("traceresponse"));

        var entry = RequestLog(logs, "/api/hello");
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("GET", entry.State["Method"]);
        Assert.Equal("200", entry.State["StatusCode"]);
        Assert.True(double.TryParse(entry.State["Duration"], out _), "Duration must be logged.");

        // traceresponse is 00-{traceId}-{spanId}-{flags}; the log scope carries the trace ID.
        var traceId = traceresponse.Split('-')[1];
        Assert.Contains(entry.Scopes, scope => scope.Contains($"TraceId={traceId}", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Personalised_names_and_query_strings_are_not_logged(string environment)
    {
        var logs = new LogCollector();
        using var client = CreateClient(logs, environment);

        await client.GetAsync($"/api/hello?name={PrivateName}", Ct);
        await client.GetAsync($"/api/hello?name={PrivateName}%0A", Ct);

        Assert.NotEmpty(logs.Entries);
        Assert.DoesNotContain(logs.Entries, e => e.AllText.Contains(PrivateName, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Entries, e => e.AllText.Contains("?name=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Request_headers_are_not_logged()
    {
        const string secret = "Bearer secret-token-value";
        var logs = new LogCollector();
        using var client = CreateClient(logs);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", secret);

        await client.GetAsync("/", Ct);

        RequestLog(logs, "/");
        Assert.DoesNotContain(logs.Entries, e => e.AllText.Contains("secret-token-value", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Client_supplied_trace_identifiers_are_not_logged()
    {
        const string suffix = "client-chosen-suffix";
        var logs = new LogCollector();
        using var client = CreateClient(logs);
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "traceparent", $"01-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01-{suffix}");

        await client.GetAsync("/", Ct);

        RequestLog(logs, "/");
        Assert.DoesNotContain(logs.Entries, e => e.AllText.Contains(suffix, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01")]
    [InlineData("01-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01")]
    [InlineData("01-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01-extension")]
    [InlineData("ff-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01")]
    [InlineData("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-zz")]
    [InlineData("00-0af7651916cd43dd8448eb211c80319c-0000000000000000-01")]
    [InlineData("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01-extra")]
    [InlineData("|client-chosen-request-id.1.")]
    public async Task Trace_fields_in_log_scopes_are_always_hexadecimal_ids(string traceparent)
    {
        var logs = new LogCollector();
        using var client = CreateClient(logs);
        client.DefaultRequestHeaders.TryAddWithoutValidation("traceparent", traceparent);

        await client.GetAsync("/", Ct);

        var scopes = string.Join(' ', RequestLog(logs, "/").Scopes);
        Assert.Matches(@"\bTraceId=[0-9a-f]{32}(\s|$)", scopes);
        Assert.Matches(@"\bSpanId=[0-9a-f]{16}(\s|$)", scopes);
        Assert.Matches(@"\bParentId=[0-9a-f]{16}(\s|$)", scopes);
        Assert.DoesNotMatch(@"\b(TraceId|SpanId|ParentId)=\S*[^0-9a-f\s]", scopes);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_probes_are_not_request_logged(string path)
    {
        var logs = new LogCollector();
        using var client = CreateClient(logs);

        var response = await client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(logs.Entries, e => e.Category == HttpLoggingCategory);
    }

    [Fact]
    public async Task Unhandled_exceptions_are_logged_as_errors_with_the_request_trace_id()
    {
        var logs = new LogCollector();
        using var client = CreateClient(logs, services: services =>
            services.AddSingleton<IOptions<GreetingOptions>>(new ThrowingOptions()));

        var response = await client.GetAsync("/api/hello", Ct);
        var traceId = Assert.Single(response.Headers.GetValues("traceresponse")).Split('-')[1];

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var error = Assert.Single(logs.Entries, e => e.Exception is InvalidOperationException);
        Assert.Equal(LogLevel.Error, error.Level);
        Assert.Contains(error.Scopes, scope => scope.Contains($"TraceId={traceId}", StringComparison.Ordinal));
        Assert.Equal("500", RequestLog(logs, "/api/hello").State["StatusCode"]);
    }

    private sealed class ThrowingOptions : IOptions<GreetingOptions>
    {
        public GreetingOptions Value => throw new InvalidOperationException("Simulated failure");
    }
}
