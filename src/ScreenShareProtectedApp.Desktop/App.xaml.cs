using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ScreenShareProtectedApp.Desktop.Audio;
using ScreenShareProtectedApp.Desktop.Configuration;
using ScreenShareProtectedApp.Desktop.Logging;

namespace ScreenShareProtectedApp.Desktop;

public partial class App : Application
{
    private readonly IHost _host;

    public App()
    {
        _host = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration(static config =>
            {
                config.Sources.Clear();
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
                config.AddEnvironmentVariables(prefix: "SCREENSHAREPROTECTEDAPP_");
            })
            .ConfigureLogging((context, logging) =>
            {
                logging.AddSecureAppLogging(context.Configuration);
            })
            .ConfigureServices((context, services) =>
            {
                services.AddScreenShareProtectedApplication(context.Configuration);
            })
            .Build();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            await _host.StartAsync();

            var logger = _host.Services.GetRequiredService<ILogger<App>>();
            var session = _host.Services.GetRequiredService<SessionContext>();
            logger.LogInformation(
                "Starting ScreenShareProtectedApp. CorrelationId={CorrelationId}, Device={Device}, User={User}, BaseDirectory={BaseDirectory}",
                session.CorrelationId,
                session.DeviceName,
                session.UserName,
                AppContext.BaseDirectory);

            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();
        }
        catch (Exception exception)
        {
            var message = "The application failed to start. Review the local logs for non-sensitive diagnostics.";
            MessageBox.Show(message, "Startup failure", MessageBoxButton.OK, MessageBoxImage.Error);

            try
            {
                var logPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ScreenShareProtectedApp",
                    "Logs");
                Directory.CreateDirectory(logPath);
                File.AppendAllText(
                    Path.Combine(logPath, "startup-failure.log"),
                    $"{DateTimeOffset.Now:O} {exception}{Environment.NewLine}");
            }
            catch
            {
                // Last-resort fallback only. Avoid crashing while logging the crash.
            }

            Shutdown(-1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            var transcriptionService = _host.Services.GetService<ISystemAudioTranscriptionService>();
            if (transcriptionService is not null)
            {
                await transcriptionService.StopAsync(CancellationToken.None);
            }

            await _host.StopAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            // Async disposal is required: singletons such as the transcription pipeline implement
            // IAsyncDisposable, and a synchronous container teardown throws for those registrations.
            if (_host is IAsyncDisposable asyncDisposableHost)
            {
                await asyncDisposableHost.DisposeAsync();
            }
            else
            {
                _host.Dispose();
            }
        }

        base.OnExit(e);
    }
}
