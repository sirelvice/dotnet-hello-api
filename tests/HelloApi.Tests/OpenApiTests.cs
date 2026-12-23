using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HelloApi.Tests;

/// <summary>OpenAPI document and Swagger UI exposure, added in PR 1.</summary>
public sealed class OpenApiTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient CreateClient(string environment) =>
        factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment)).CreateClient();

    private async Task<JsonElement> GetDocumentAsync()
    {
        using var client = CreateClient("Development");
        using var stream = await client.GetStreamAsync("/openapi/v1.json", Ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: Ct);
        return document.RootElement.Clone();
    }

    private static JsonElement ResolveSchema(JsonElement root, JsonElement schema)
    {
        if (schema.TryGetProperty("$ref", out var reference))
        {
            var name = reference.GetString()!.Split('/')[^1];
            return root.GetProperty("components").GetProperty("schemas").GetProperty(name);
        }

        return schema;
    }

    private static JsonElement ResponseSchema(JsonElement root, string path, string status, string mediaType) =>
        ResolveSchema(root, root.GetProperty("paths").GetProperty(path).GetProperty("get")
            .GetProperty("responses").GetProperty(status)
            .GetProperty("content").GetProperty(mediaType).GetProperty("schema"));

    private static string[] PropertyNames(JsonElement schema) =>
        [.. schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order()];

    [Fact]
    public async Task Swagger_ui_is_served_at_swagger_in_development()
    {
        using var client = CreateClient("Development");

        var response = await client.GetAsync("/swagger", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/swagger")]
    [InlineData("/swagger/index.html")]
    public async Task OpenApi_and_swagger_ui_are_unavailable_in_production(string path)
    {
        using var client = CreateClient("Production");

        var response = await client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Status_operation_describes_its_response_schema()
    {
        var root = await GetDocumentAsync();

        var operation = root.GetProperty("paths").GetProperty("/").GetProperty("get");
        Assert.Equal("GetStatus", operation.GetProperty("operationId").GetString());

        var schema = ResponseSchema(root, "/", "200", "application/json");
        Assert.Equal(["app", "framework", "status"], PropertyNames(schema));
    }

    [Fact]
    public async Task Greeting_operation_describes_name_parameter_and_responses()
    {
        var root = await GetDocumentAsync();

        var operation = root.GetProperty("paths").GetProperty("/api/hello").GetProperty("get");
        Assert.Equal("GetGreeting", operation.GetProperty("operationId").GetString());

        var parameter = Assert.Single(operation.GetProperty("parameters").EnumerateArray());
        Assert.Equal("name", parameter.GetProperty("name").GetString());
        Assert.Equal("query", parameter.GetProperty("in").GetString());
        Assert.False(parameter.TryGetProperty("required", out var required) && required.GetBoolean());

        var ok = ResponseSchema(root, "/api/hello", "200", "application/json");
        Assert.Equal(["message"], PropertyNames(ok));

        var badRequest = ResponseSchema(root, "/api/hello", "400", "application/problem+json");
        Assert.Contains("errors", PropertyNames(badRequest));
    }
}
