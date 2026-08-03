using System.Windows;
using Microsoft.Extensions.Logging;

namespace ScreenShareProtectedApp.Desktop.Security;

public abstract class CaptureProtectedWindow : Window
{
    private readonly ICaptureProtectionService _captureProtectionService;
    private readonly ILogger _logger;

    protected CaptureProtectedWindow(ICaptureProtectionService captureProtectionService, ILogger logger)
    {
        _captureProtectionService = captureProtectionService;
        _logger = logger;
        SourceInitialized += OnWindowSourceInitialized;
    }

    public CaptureProtectionResult? LastProtectionResult { get; private set; }

    protected virtual bool AutoProtectOnSourceInitialized => true;

    public Task<CaptureProtectionResult> EnableCaptureProtectionAsync()
    {
        return ExecuteProtectionOperationAsync(() => _captureProtectionService.EnableAsync(this));
    }

    public Task<CaptureProtectionResult> DisableCaptureProtectionAsync()
    {
        return ExecuteProtectionOperationAsync(() => _captureProtectionService.DisableAsync(this));
    }

    public CaptureProtectionResult RefreshCaptureProtectionStatus()
    {
        LastProtectionResult = _captureProtectionService.GetStatus(this);
        OnProtectionChanged(LastProtectionResult);
        return LastProtectionResult;
    }

    protected virtual void OnProtectionChanged(CaptureProtectionResult result)
    {
    }

    private async void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        if (!AutoProtectOnSourceInitialized)
        {
            return;
        }

        await ExecuteProtectionOperationAsync(() => _captureProtectionService.EnableAsync(this));
    }

    private async Task<CaptureProtectionResult> ExecuteProtectionOperationAsync(
        Func<Task<CaptureProtectionResult>> action)
    {
        try
        {
            LastProtectionResult = await action();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "An unexpected error occurred while changing capture protection.");
            LastProtectionResult = CaptureProtectionResult.Failure(
                DisplayAffinity.ExcludeFromCapture,
                DisplayAffinity.None,
                0,
                "An unexpected error occurred while applying capture protection.",
                0,
                Environment.OSVersion.VersionString);
        }

        OnProtectionChanged(LastProtectionResult);
        return LastProtectionResult;
    }
}
