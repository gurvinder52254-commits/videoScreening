using System.IO;
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace ScreenShareProtectedApp.Desktop.Logging;

public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentDictionary<string, RollingFileLogger> _loggers = new(StringComparer.OrdinalIgnoreCase);
    private readonly RollingFileLoggerOptions _options;
    private readonly object _sync = new();

    public RollingFileLoggerProvider(RollingFileLoggerOptions options)
    {
        _options = options;
        Directory.CreateDirectory(_options.DirectoryPath);
        PruneOldLogs();
    }

    public ILogger CreateLogger(string categoryName)
    {
        return _loggers.GetOrAdd(categoryName, category => new RollingFileLogger(category, this));
    }

    public void Dispose()
    {
        _loggers.Clear();
    }

    internal void Write(string categoryName, LogLevel logLevel, string message, Exception? exception)
    {
        var logPath = Path.Combine(
            _options.DirectoryPath,
            $"{_options.FilePrefix}-{DateTimeOffset.Now:yyyyMMdd}.log");

        var line = $"{DateTimeOffset.Now:O} [{logLevel}] {categoryName}: {message}";

        lock (_sync)
        {
            File.AppendAllText(logPath, line + Environment.NewLine);
            if (exception is not null)
            {
                File.AppendAllText(logPath, exception + Environment.NewLine);
            }
        }
    }

    private void PruneOldLogs()
    {
        try
        {
            var cutoff = DateTimeOffset.Now.AddDays(-_options.RetentionDays);
            foreach (var file in Directory.EnumerateFiles(_options.DirectoryPath, "*.log"))
            {
                var info = new FileInfo(file);
                if (info.CreationTimeUtc < cutoff.UtcDateTime && info.LastWriteTimeUtc < cutoff.UtcDateTime)
                {
                    info.Delete();
                }
            }
        }
        catch
        {
            // Local log maintenance is best effort only.
        }
    }
}
