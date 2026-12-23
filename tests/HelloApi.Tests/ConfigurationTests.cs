using System.Net;
using System.Net.Http.Json;
using HelloApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace HelloApi.Tests;

/// <summary>Greeting configuration, added in PR 1.</summary>
public sealed class ConfigurationTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WebApplicationFactory<Program> WithDefaultMessage(string? message) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Greeting:DefaultMessage"] = message,
            })));

    [Fact]
    public async Task Default_message_can_be_overridden_by_configuration()
    {
        using var client = WithDefaultMessage("G'day from configuration").CreateClient();

        var response = await client.GetAsync("/api/hello", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<GreetingResponse>(Ct);
        Assert.Equal("G'day from configuration", body?.Message);
    }

    [Fact]
    public async Task Personalised_greeting_ignores_configured_default()
    {
        using var client = WithDefaultMessage("G'day from configuration").CreateClient();

        var body = await client.GetFromJsonAsync<GreetingResponse>("/api/hello?name=Alex", Ct);

        Assert.Equal("Hello, Alex!", body?.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Invalid_default_message_fails_at_startup(string message)
    {
        var configured = WithDefaultMessage(message);

        var exception = Assert.Throws<OptionsValidationException>(() => configured.CreateClient());
        Assert.Contains(nameof(GreetingOptions.DefaultMessage), exception.Message);
    }
}
