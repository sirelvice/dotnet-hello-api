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
public sealed class ErrorHandlingTests(HelloApiFactory factory)
    : IClassFixture<HelloApiFactory>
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

    [Theory]
    [InlineData("GET", "/does-not-exist", HttpStatusCode.NotFound, "Status Code: 404; Not Found")]
    [InlineData("DELETE", "/api/hello", HttpStatusCode.MethodNotAllowed, "Status Code: 405; Method Not Allowed")]
    public async Task Status_code_errors_use_plain_text_when_the_client_does_not_accept_json(
        string method, string path, HttpStatusCode status, string text)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Accept.ParseAdd("text/html");

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        // The framework pads this body with trailing spaces.
        Assert.Equal(text, (await response.Content.ReadAsStringAsync(Ct)).TrimEnd());
    }

    [Fact]
    public async Task Validation_errors_use_problem_details_whatever_the_accept_header()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/hello?name=%20");
        request.Headers.Accept.ParseAdd("text/html");

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Unhandled_exception_has_an_empty_body_when_the_client_does_not_accept_json()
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
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/hello");
        request.Headers.Accept.ParseAdd("text/html");

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsStringAsync(Ct));
    }

    private sealed class ThrowingOptions(string message) : IOptions<GreetingOptions>
    {
        public GreetingOptions Value => throw new InvalidOperationException(message);
    }
}
