using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MySync.LocalSiteHost.Hosting;

/// <summary>
/// ASP.NET Core's logs, through the CLI's own logger factory (Serilog to stderr), filtered: request
/// logging (<c>Microsoft.AspNetCore.Hosting.Diagnostics</c>, which writes query strings, and the first
/// request carries the token) never; the rest of ASP.NET Core only at Warning and above, which carries
/// no request line. The server logs its own requests, without the query, at Debug (<c>--verbose</c>).
/// The CLI owns the inner factory: disposing this does nothing.
/// </summary>
internal sealed class LocalSiteLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    private const string AspNetCore = "Microsoft.AspNetCore";

    public ILogger CreateLogger(string categoryName)
    {
        if (categoryName.StartsWith("Microsoft.AspNetCore.Hosting", StringComparison.Ordinal))
        {
            return NullLogger.Instance;
        }

        ILogger logger = inner.CreateLogger(categoryName);
        return categoryName.StartsWith(AspNetCore, StringComparison.Ordinal) ? new WarningsOnly(logger) : logger;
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
