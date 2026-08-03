using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ScreenShareProtectedApp.Desktop.Logging;

public static class LoggingExtensions
{
    public static ILoggingBuilder AddSecureAppLogging(this ILoggingBuilder logging, IConfiguration configuration)
    {
        logging.ClearProviders();
        logging.AddConfiguration(configuration.GetSection("Logging"));
        logging.AddDebug();

        if (OperatingSystem.IsWindows())
        {
            logging.AddEventLog(settings => settings.SourceName = "ScreenShareProtectedApp");
        }

        logging.AddProvider(new RollingFileLoggerProvider(new RollingFileLoggerOptions()));

        return logging;
    }
}
