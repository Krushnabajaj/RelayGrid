using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// Records every log line written by hosted services in the test run (message, exception and scopes), so tests can
/// assert what must never appear in logs: secrets, tokens and payload contents (SECURITY.md §8).
/// </summary>
public sealed class LogCapture : ILoggerProvider, ISupportExternalScope
{
    private const int MaxEntries = 200_000;
    private readonly ConcurrentQueue<string> _entries = new();
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public static LogCapture Instance { get; } = new();

    public IEnumerable<string> Entries => _entries;

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    private void Add(string entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > MaxEntries && _entries.TryDequeue(out _))
        {
        }
    }

    private sealed class Logger(LogCapture owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var scopes = new List<string>();
            owner._scopes.ForEachScope((scope, list) => list.Add(scope?.ToString() ?? string.Empty), scopes);
            owner.Add($"{logLevel}|{category}|{formatter(state, exception)}|{exception}|{string.Join(";", scopes)}");
        }
    }
}
