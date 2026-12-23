using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace HelloApi.Tests;

/// <summary>The traceresponse header and its link to Problem Details, added in PR 3.</summary>
public sealed partial class CorrelationTests(HelloApiFactory factory) : IClassFixture<HelloApiFactory>
{
    private const string ClientTraceId = "0af7651916cd43dd8448eb211c80319c";
    private const string ClientSpanId = "b7ad6b7169203331";

    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The W3C traceparent format: version-traceid-spanid-flags.
    [GeneratedRegex("^00-(?<traceId>[0-9a-f]{32})-(?<spanId>[0-9a-f]{16})-[0-9a-f]{2}$")]
    private static partial Regex TraceContextId();

    private static string TraceIdFrom(HttpResponseMessage response) => IdsFrom(response).TraceId;

    private static (string TraceId, string SpanId) IdsFrom(HttpResponseMessage response)
    {
        var value = Assert.Single(response.Headers.GetValues("traceresponse"));
        var match = TraceContextId().Match(value);
        Assert.True(match.Success, $"traceresponse '{value}' is not a W3C trace context ID.");
        return (match.Groups["traceId"].Value, match.Groups["spanId"].Value);
    }

    private Task<HttpResponseMessage> SendAsync(string path, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return _client.SendAsync(request, Ct);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/hello")]
    [InlineData("/health/live")]
    public async Task Successful_responses_include_a_trace_context_id(string path)
    {
        var response = await SendAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        TraceIdFrom(response);
    }

    [Fact]
    public async Task Each_request_gets_its_own_trace_id()
    {
        var first = TraceIdFrom(await SendAsync("/"));
        var second = TraceIdFrom(await SendAsync("/"));

        Assert.NotEqual(first, second);
    }

    [Theory]
    [InlineData("/does-not-exist", HttpStatusCode.NotFound)]
    [InlineData("/api/hello?name=%20", HttpStatusCode.BadRequest)]
    public async Task Problem_details_trace_id_matches_the_traceresponse_header(string path, HttpStatusCode status)
    {
        var response = await SendAsync(path);

        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.NotNull(problem);
        Assert.Equal(
            Assert.Single(response.Headers.GetValues("traceresponse")),
            problem.Extensions["traceId"]?.ToString());
    }

    [Fact]
    public async Task Valid_w3c_traceparent_continues_the_callers_trace()
    {
        var response = await SendAsync("/", ("traceparent", $"00-{ClientTraceId}-b7ad6b7169203331-01"));

        Assert.Equal(ClientTraceId, TraceIdFrom(response));
    }

    // .NET continues a trace when traceparent has a valid trace ID and parent span ID,
    // and a version other than ff with exactly four fields. Anything else starts a new
    // trace. Either way the app creates a new span ID for the request.
    [Theory]
    [InlineData($"00-{ClientTraceId}-{ClientSpanId}-01", true)]
    [InlineData($"01-{ClientTraceId}-{ClientSpanId}-01", true)]
    [InlineData($"01-{ClientTraceId}-{ClientSpanId}-01-extension", false)]
    [InlineData($"ff-{ClientTraceId}-{ClientSpanId}-01", false)]
    [InlineData($"00-{ClientTraceId}-{ClientSpanId}-zz", false)]
    [InlineData($"00-{ClientTraceId}-0000000000000000-01", false)]
    [InlineData($"00-{ClientTraceId}-{ClientSpanId}-01-extra", false)]
    public async Task Traceparent_continues_the_trace_only_when_it_can_be_parsed(string traceparent, bool continues)
    {
        var response = await SendAsync("/", ("traceparent", traceparent));

        var (traceId, spanId) = IdsFrom(response);
        if (continues)
        {
            Assert.Equal(ClientTraceId, traceId);
        }
        else
        {
            Assert.NotEqual(ClientTraceId, traceId);
        }

        Assert.NotEqual(ClientSpanId, spanId);
    }

    [Theory]
    [InlineData("traceparent", "not-a-trace-context-id")]
    [InlineData("traceparent", "00-00000000000000000000000000000000-b7ad6b7169203331-01")]
    [InlineData("traceparent", $"01-{ClientTraceId}-b7ad6b7169203331-01-client-chosen-suffix")]
    [InlineData("Request-Id", "|client-chosen-request-id.1.")]
    [InlineData("X-Correlation-Id", "attacker-chosen-value")]
    [InlineData("X-Request-Id", "attacker-chosen-value")]
    public async Task Other_client_supplied_identifiers_are_not_echoed(string header, string value)
    {
        var response = await SendAsync("/", (header, value));

        var traceId = TraceIdFrom(response);
        Assert.DoesNotContain(value, Assert.Single(response.Headers.GetValues("traceresponse")));
        Assert.NotEqual("00000000000000000000000000000000", traceId);
        Assert.False(response.Headers.Contains(header), $"The {header} header must not be echoed.");
    }

    [Fact]
    public async Task Problem_details_do_not_echo_a_non_w3c_trace_identifier()
    {
        const string suffix = "client-chosen-suffix";
        var response = await SendAsync("/does-not-exist", ("traceparent", $"01-{ClientTraceId}-b7ad6b7169203331-01-{suffix}"));

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        var traceId = problem?.Extensions["traceId"]?.ToString();
        Assert.NotNull(traceId);
        Assert.Matches(TraceContextId(), traceId);
        Assert.DoesNotContain(suffix, traceId, StringComparison.Ordinal);
    }
}
