using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using HelloApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HelloApi.Tests;

/// <summary>Greeting configuration, added in PR 1.</summary>
public sealed class ConfigurationTests(HelloApiFactory factory)
    : IClassFixture<HelloApiFactory>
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
        var logs = new ErrorLogCollector();
        var configured = WithDefaultMessage(message)
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));

        // The host always fails to start. WebApplicationFactory usually rethrows the
        // validation exception, but if the failed host is disposed first it throws
        // ObjectDisposedException instead, so the exception type is timing-dependent.
        // The host logs the validation failure before it is disposed, so assert on that.
        Assert.ThrowsAny<Exception>(() => configured.CreateClient());

        var failure = Assert.Single(logs.Exceptions.OfType<OptionsValidationException>());
        Assert.Contains(nameof(GreetingOptions.DefaultMessage), failure.Message);
    }

    /// <summary>Collects exceptions logged at error level or above.</summary>
    private sealed class ErrorLogCollector : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<Exception> Exceptions { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel) && exception is not null)
            {
                Exceptions.Enqueue(exception);
            }
        }

        public void Dispose()
        {
        }
    }
}
