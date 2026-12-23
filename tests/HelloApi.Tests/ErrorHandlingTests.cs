using System.Net;
using System.Net.Http.Json;
using HelloApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HelloApi.Tests;

/// <summary>Problem Details error responses, added in PR 1.</summary>
public sealed class ErrorHandlingTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string ProblemJson = "application/problem+json";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unknown_route_returns_404_problem_details()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/does-not-exist", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal(404, problem?.Status);
    }

    [Fact]
    public async Task Unsupported_method_returns_405_with_allow_header_and_problem_details()
    {
        using var client = factory.CreateClient();

        var response = await client.DeleteAsync("/api/hello", Ct);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Contains("GET", response.Content.Headers.Allow);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal(405, problem?.Status);
    }

    [Fact]
    public async Task Unhandled_exception_in_production_returns_500_without_internal_details()
    {
        const string secret = "internal failure detail";
        using var client = factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureServices(services =>
                    services.AddSingleton<IOptions<GreetingOptions>>(new ThrowingOptions(secret)));
            })
            .CreateClient();

        var response = await client.GetAsync("/api/hello", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(secret, body);
        Assert.DoesNotContain(nameof(InvalidOperationException), body);
        Assert.DoesNotContain(" at ", body);
    }

    private sealed class ThrowingOptions(string message) : IOptions<GreetingOptions>
    {
        public GreetingOptions Value => throw new InvalidOperationException(message);
    }
}
