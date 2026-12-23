using System.Net.Http.Json;
using HelloApi;

namespace HelloApi.Tests;

/// <summary>
/// Tests that change process-wide environment variables. They run in their own
/// collection with parallelisation disabled, so no other test can observe the change.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection;

[Collection(typeof(ProcessEnvironmentCollection))]
public sealed class EnvironmentIsolationTests
{
    private const string VariableName = "Greeting__DefaultMessage";

    [Theory]
    [InlineData("Message from the test machine")]
    [InlineData("   ")]
    public async Task Test_host_ignores_machine_environment_variables(string value)
    {
        var original = Environment.GetEnvironmentVariable(VariableName);
        Environment.SetEnvironmentVariable(VariableName, value);
        try
        {
            await using var factory = new HelloApiFactory();
            using var client = factory.CreateClient();

            var body = await client.GetFromJsonAsync<GreetingResponse>(
                "/api/hello", TestContext.Current.CancellationToken);

            Assert.Equal("Hello from Tommy in Nairobi! 🚀 Powered by .NET 10", body?.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(VariableName, original);
        }
    }
}
