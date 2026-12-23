var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "HelloApi v1"));
}

// Health check
app.MapGet("/", () => Results.Ok(new { status = "ok", app = "HelloApi", framework = ".NET" }));

// Main endpoint
app.MapGet("/api/hello", () => Results.Ok(new
{
    message = "Hello from Tommy in Nairobi! 🚀 Powered by .NET 10"
}))
.WithName("HelloEndpoint");

app.Run();
