using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace HelloApi.Tests;

/// <summary>A log entry captured by <see cref="LogCollector"/>.</summary>
/// <param name="Category">The logger category.</param>
/// <param name="Level">The log level.</param>
/// <param name="Message">The formatted message.</param>
/// <param name="Exception">The logged exception, if any.</param>
/// <param name="State">The structured values of the entry.</param>
/// <param name="Scopes">The text of every active scope and its values.</param>
public sealed record LogEntry(
    string Category,
    LogLevel Level,
    string Message,
    Exception? Exception,
    IReadOnlyDictionary<string, string?> State,
    IReadOnlyList<string> Scopes)
{
    /// <summary>All text in the entry, for checking that a value was never logged.</summary>
    public string AllText =>
        string.Join('\n', [Message, .. State.Select(p => $"{p.Key}={p.Value}"), .. Scopes, Exception?.ToString()]);
}

/// <summary>
/// Captures every log entry the test host writes, including structured state and scopes.
/// The app's normal logging configuration still decides which entries are written.
/// </summary>
public sealed class LogCollector : ILoggerProvider, ISupportExternalScope
{
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public ConcurrentQueue<LogEntry> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    private static IEnumerable<KeyValuePair<string, string?>> Values(object? state) =>
        state is IEnumerable<KeyValuePair<string, object?>> pairs
            ? pairs.Select(p => KeyValuePair.Create(p.Key, p.Value?.ToString()))
            : [];

    private sealed class Logger(LogCollector owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var scopes = new List<string>();
            owner._scopes.ForEachScope(
                (scope, list) => list.Add(string.Join(' ', [scope?.ToString(), .. Values(scope).Select(p => $"{p.Key}={p.Value}")])),
                scopes);

            owner.Entries.Enqueue(new LogEntry(
                category,
                logLevel,
                formatter(state, exception),
                exception,
                Values(state).ToDictionary(p => p.Key, p => p.Value),
                scopes));
        }
    }
}
