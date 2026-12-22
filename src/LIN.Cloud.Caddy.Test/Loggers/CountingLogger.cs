using Microsoft.Extensions.Logging;

namespace LIN.Cloud.Caddy.Test.Loggers;

internal class CountingLogger<T> : ILogger<T>
{
    private readonly List<LogLevel> _levels = [];

    public int Count(LogLevel level)
    {
        lock (_levels)
            return _levels.Count(l => l == level);
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return true;
    }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_levels)
            _levels.Add(logLevel);
    }
}
