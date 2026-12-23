using System.Diagnostics;

namespace HelloApi.Tests;

/// <summary>
/// Start-up failures of the real process: exit code 1 and a diagnostic on
/// standard error that never repeats configuration values.
/// </summary>
public sealed class StartupFailureTests : IDisposable
{
    private const string Marker = "ConfigMarker4711";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _contentRoot =
        Directory.CreateTempSubdirectory("hello-api-startup-").FullName;

    public void Dispose() => Directory.Delete(_contentRoot, recursive: true);

    [Fact]
    public async Task Unrecognised_failure_lists_exception_types_without_the_configured_value()
    {
        var result = await RunAsync(new() { ["Logging__LogLevel__Default"] = Marker });

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("HelloApi could not start: the host could not be created.", result.StandardError);
        Assert.Contains("Cause: not recognised.", result.StandardError);
        Assert.Contains("Exception types: System.InvalidOperationException", result.StandardError);
        Assert.DoesNotContain(Marker, result.StandardError);
        Assert.DoesNotContain(Marker, result.StandardOutput);
    }

    [Fact]
    public async Task Invalid_greeting_is_described_without_the_configured_value()
    {
        var tooLong = string.Concat(Enumerable.Repeat(Marker, 20));

        var result = await RunAsync(new() { ["Greeting__DefaultMessage"] = tooLong });

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("HelloApi stopped: the host failed to start or run.", result.StandardError);
        Assert.Contains("Cause: the GreetingOptions settings are invalid.", result.StandardError);
        Assert.Contains("Microsoft.Extensions.Options.OptionsValidationException", result.StandardError);
        Assert.DoesNotContain(Marker, result.StandardError);
    }

    [Fact]
    public async Task Malformed_settings_file_is_described_without_its_content()
    {
        await File.WriteAllTextAsync(
            Path.Combine(_contentRoot, "appsettings.json"),
            $$"""{ "Greeting": { "DefaultMessage": "{{Marker}}" """,
            Ct);

        var result = await RunAsync([]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("HelloApi could not start: the host could not be created.", result.StandardError);
        Assert.Contains("Cause: a JSON configuration file, such as appsettings.json, is not valid JSON.", result.StandardError);
        Assert.Contains("System.IO.InvalidDataException", result.StandardError);
        Assert.DoesNotContain(Marker, result.StandardError);
        Assert.DoesNotContain(_contentRoot, result.StandardError);
    }

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    // Runs the built HelloApi.dll, which the project reference copies next to the
    // tests, with its own content root and a dynamic port.
    private async Task<ProcessResult> RunAsync(Dictionary<string, string> environment)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } hostPath
            ? hostPath
            : "dotnet";
        var startInfo = new ProcessStartInfo(dotnet)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _contentRoot,
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "HelloApi.dll"));
        startInfo.ArgumentList.Add("--contentRoot");
        startInfo.ArgumentList.Add(_contentRoot);
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        foreach (var (name, value) in environment)
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start HelloApi.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(Ct);
        var standardError = process.StandardError.ReadToEndAsync(Ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new ProcessResult(process.ExitCode, await standardOutput, await standardError);
    }
}
