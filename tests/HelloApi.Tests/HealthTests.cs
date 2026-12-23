using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HelloApi.Tests;

/// <summary>Liveness and readiness endpoints, added in PR 3.</summary>
public sealed class HealthTests(HelloApiFactory factory) : IClassFixture<HelloApiFactory>
{
    private const string FailureDetail = "dependency connection string and internal detail";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertHealthAsync(HttpClient client, string path, HttpStatusCode status, string body)
    {
        var response = await client.GetAsync(path, Ct);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(body, await response.Content.ReadAsStringAsync(Ct));
        Assert.True(response.Headers.CacheControl?.NoStore, "Health responses must not be cached.");
    }

    [Theory]
    [InlineData("Development", "/health/live")]
    [InlineData("Development", "/health/ready")]
    [InlineData("Production", "/health/live")]
    [InlineData("Production", "/health/ready")]
    public async Task Health_endpoints_report_healthy(string environment, string path)
    {
        using var client = factory.WithWebHostBuilder(b => b.UseEnvironment(environment)).CreateClient();

        await AssertHealthAsync(client, path, HttpStatusCode.OK, "Healthy");
    }

    [Fact]
    public async Task Failing_readiness_check_affects_readiness_but_not_liveness()
    {
        // The app has no readiness checks of its own. Add a failing one to show how
        // the two endpoints differ when a dependency check is introduced.
        using var client = factory
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddHealthChecks().AddCheck(
                    "failing-dependency",
                    () => HealthCheckResult.Unhealthy(FailureDetail),
                    tags: ["ready"])))
            .CreateClient();

        await AssertHealthAsync(client, "/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy");
        await AssertHealthAsync(client, "/health/live", HttpStatusCode.OK, "Healthy");
    }

    [Fact]
    public async Task Root_endpoint_is_not_affected_by_health_status()
    {
        using var client = factory
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddHealthChecks().AddCheck(
                    "failing-dependency", () => HealthCheckResult.Unhealthy(), tags: ["ready"])))
            .CreateClient();

        var response = await client.GetAsync("/", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
