using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HelloApi.Tests;

/// <summary>
/// Characterisation tests for the behaviour of the original capstone API.
/// These contracts must keep working as the application evolves.
/// </summary>
public sealed class OriginalContractTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    private sealed record StatusBody(string Status, string App, string Framework);

    private sealed record GreetingBody(string Message);

    [Fact]
    public async Task Root_returns_original_status_contract()
    {
        var response = await _client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<StatusBody>(TestContext.Current.CancellationToken);
        Assert.Equal(new StatusBody("ok", "HelloApi", ".NET"), body);
    }

    [Fact]
    public async Task Hello_returns_original_default_greeting()
    {
        var response = await _client.GetAsync("/api/hello", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<GreetingBody>(TestContext.Current.CancellationToken);
        Assert.Equal("Hello from Tommy in Nairobi! 🚀 Powered by .NET 10", body?.Message);
    }

    [Fact]
    public async Task Unknown_route_returns_404()
    {
        var response = await _client.GetAsync("/does-not-exist", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Unsupported_method_returns_405()
    {
        var response = await _client.PostAsync("/api/hello", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    // The OpenAPI document moved from /swagger/v1/swagger.json to /openapi/v1.json
    // when Swashbuckle generation was replaced by Microsoft.AspNetCore.OpenApi.
    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/swagger/index.html")]
    public async Task Swagger_is_available_in_development(string path)
    {
        using var client = factory.WithWebHostBuilder(b => b.UseEnvironment("Development")).CreateClient();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/swagger/index.html")]
    public async Task Swagger_is_unavailable_in_production(string path)
    {
        using var client = factory.WithWebHostBuilder(b => b.UseEnvironment("Production")).CreateClient();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
