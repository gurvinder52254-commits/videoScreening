using Microsoft.Extensions.Logging;

namespace ScreenShareProtectedApp.Desktop.Logging;

public sealed class RollingFileLogger : ILogger
{
    private readonly string _categoryName;
    private readonly RollingFileLoggerProvider _provider;

    public RollingFileLogger(string categoryName, RollingFileLoggerProvider provider)
    {
        _categoryName = categoryName;
        _provider = provider;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return logLevel != LogLevel.None;
    }

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var message = formatter(state, exception);
        if (string.IsNullOrWhiteSpace(message) && exception is null)
        {
            return;
        }

        _provider.Write(_categoryName, logLevel, message, exception);
    }
}
