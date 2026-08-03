using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScreenShareProtectedApp.Desktop.Views;

namespace ScreenShareProtectedApp.Desktop.Services;

public sealed class WindowManager : IWindowManager
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<WindowManager> _logger;

    public WindowManager(IServiceProvider serviceProvider, ILogger<WindowManager> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public void ShowProtectedSecondaryWindow(Window? owner)
    {
        var window = _serviceProvider.GetRequiredService<ProtectedSecondaryWindow>();
        window.Owner = owner;
        window.Show();

        _logger.LogInformation("Opened a protected secondary window.");
    }

    public void ShowUnprotectedTestWindow(Window? owner)
    {
        var window = _serviceProvider.GetRequiredService<UnprotectedTestWindow>();
        window.Owner = owner;
        window.Show();

        _logger.LogInformation("Opened an intentionally unprotected test window.");
    }
}
