using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Hosting;

namespace HelloApi.Tests;

/// <summary>
/// Test host for the API. It runs in the Development environment and ignores
/// environment variables on the test machine, so a variable such as
/// <c>Greeting__DefaultMessage</c> cannot change test results. Tests that need
/// different configuration add it to their own host with <c>WithWebHostBuilder</c>.
/// </summary>
public sealed class HelloApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            foreach (var source in config.Sources.OfType<EnvironmentVariablesConfigurationSource>().ToList())
            {
                config.Sources.Remove(source);
            }
        });
    }
}
