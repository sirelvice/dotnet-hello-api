using System.Net;
using System.Net.Http.Json;
using HelloApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HelloApi.Tests;

/// <summary>Personalised greetings and name validation, added in PR 1.</summary>
public sealed class GreetingTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<HttpResponseMessage> GetGreetingAsync(string name) =>
        _client.GetAsync($"/api/hello?name={Uri.EscapeDataString(name)}", Ct);

    private static async Task AssertGreetingAsync(HttpResponseMessage response, string expectedMessage)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<GreetingResponse>(Ct);
        Assert.Equal(expectedMessage, body?.Message);
    }

    private static async Task AssertNameRejectedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(Ct);
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.True(problem.Errors.ContainsKey("name"), "Expected a validation error for 'name'.");
    }

    [Fact]
    public async Task Name_returns_personalised_greeting()
    {
        await AssertGreetingAsync(await GetGreetingAsync("Alex"), "Hello, Alex!");
    }

    [Theory]
    [InlineData("  Alex  ")]
    [InlineData("\u00A0Alex\u3000")]
    public async Task Name_surrounding_whitespace_is_trimmed(string name)
    {
        await AssertGreetingAsync(await GetGreetingAsync(name), "Hello, Alex!");
    }

    [Theory]
    [InlineData("?name=Alex&name=Sam")]
    [InlineData("?name=Alex&name=")]
    [InlineData("?name=Alex&NAME=Sam")]
    public async Task Repeated_name_is_rejected(string query)
    {
        await AssertNameRejectedAsync(await _client.GetAsync($"/api/hello{query}", Ct));
    }

    [Theory]
    [InlineData("José")]
    [InlineData("Zoë")]
    [InlineData("O'Brien")]
    [InlineData("Mary-Jane")]
    [InlineData("Ngũgĩ wa Thiong'o")]
    [InlineData("Nguyễn Văn An")]
    [InlineData("李小龍")]
    [InlineData("محمد")]
    [InlineData("Ελένη")]
    public async Task International_names_spaces_apostrophes_and_hyphens_are_accepted(string name)
    {
        await AssertGreetingAsync(await GetGreetingAsync(name), $"Hello, {name}!");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\u00A0\u3000")]
    public async Task Empty_or_whitespace_name_is_rejected(string name)
    {
        await AssertNameRejectedAsync(await GetGreetingAsync(name));
    }

    [Fact]
    public async Task Name_of_maximum_length_is_accepted()
    {
        var name = new string('a', HelloEndpoints.MaxNameLength);

        await AssertGreetingAsync(await GetGreetingAsync(name), $"Hello, {name}!");
    }

    [Fact]
    public async Task Name_over_maximum_length_is_rejected()
    {
        var name = new string('a', HelloEndpoints.MaxNameLength + 1);

        await AssertNameRejectedAsync(await GetGreetingAsync(name));
    }

    [Fact]
    public async Task Maximum_length_is_measured_after_trimming()
    {
        var name = new string('a', HelloEndpoints.MaxNameLength);

        await AssertGreetingAsync(await GetGreetingAsync($"   {name}   "), $"Hello, {name}!");
    }

    [Fact]
    public async Task Maximum_length_counts_characters_outside_the_basic_multilingual_plane_once()
    {
        // U+20000 is a CJK ideograph encoded as a UTF-16 surrogate pair.
        var name = string.Concat(Enumerable.Repeat("\U00020000", HelloEndpoints.MaxNameLength));

        await AssertGreetingAsync(await GetGreetingAsync(name), $"Hello, {name}!");
    }

    [Theory]
    [InlineData("Al\u0000ex")]
    [InlineData("Al\tex")]
    [InlineData("Al\nex")]
    [InlineData("Al\u001Bex")]
    [InlineData("Al\u007Fex")]
    [InlineData("Al\u0085ex")]
    [InlineData("\nAlex")]
    [InlineData("Alex\r\n")]
    [InlineData("\tAlex\t")]
    [InlineData("  Alex\u0000  ")]
    public async Task Name_with_control_characters_is_rejected_before_or_after_trimming(string name)
    {
        await AssertNameRejectedAsync(await GetGreetingAsync(name));
    }

    [Theory]
    [InlineData("\u202EAlex")]
    [InlineData("Al\u2066ex\u2069")]
    [InlineData("Alex\u200F")]
    [InlineData("\u061CAlex")]
    public async Task Name_with_bidirectional_formatting_characters_is_rejected(string name)
    {
        await AssertNameRejectedAsync(await GetGreetingAsync(name));
    }
}
