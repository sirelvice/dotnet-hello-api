using System.ComponentModel.DataAnnotations;

namespace HelloApi;

/// <summary>
/// Greeting settings bound from the "Greeting" configuration section.
/// Override with any configuration provider, for example the
/// <c>Greeting__DefaultMessage</c> environment variable.
/// </summary>
public sealed class GreetingOptions
{
    public const string SectionName = "Greeting";

    /// <summary>The message returned by <c>GET /api/hello</c> when no name is supplied.</summary>
    [Required(AllowEmptyStrings = false)]
    [MaxLength(200)]
    public string DefaultMessage { get; set; } = "Hello from Tommy in Nairobi! 🚀 Powered by .NET 10";
}
