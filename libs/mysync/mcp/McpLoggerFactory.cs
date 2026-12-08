using Microsoft.Extensions.Logging;

namespace MySync.Mcp;

/// <summary>
/// The SDK's logs, through the CLI's own logger factory (Serilog to stderr), at Warning and above
/// only: below that the SDK writes message traffic, and a <c>kv_set</c> argument is a secret. The
/// connector logs its own tool calls (the tool's name, never an argument) at Debug. The CLI owns the
/// inner factory: disposing this does nothing.
/// </summary>
internal sealed class McpLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName)
    {
        ILogger logger = inner.CreateLogger(categoryName);
        return categoryName.StartsWith("ModelContextProtocol", StringComparison.Ordinal) ? new WarningsOnly(logger) : logger;
    }

    public void AddProvider(ILoggerProvider provider)
    {
        // The CLI configures logging; nothing is added here.
    }

    public void Dispose()
    {
        // The inner factory is the CLI's.
    }

    private sealed class WarningsOnly(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning && inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                inner.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
