namespace HelloApi;

/// <summary>Basic information about the running API.</summary>
/// <param name="Status">Always "ok" while the API is serving requests.</param>
/// <param name="App">The application name.</param>
/// <param name="Framework">The framework the API runs on.</param>
public sealed record StatusResponse(string Status, string App, string Framework);

/// <summary>A greeting message.</summary>
/// <param name="Message">The greeting text.</param>
public sealed record GreetingResponse(string Message);
