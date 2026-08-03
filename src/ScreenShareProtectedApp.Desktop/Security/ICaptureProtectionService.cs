using System.Windows;

namespace ScreenShareProtectedApp.Desktop.Security;

public interface ICaptureProtectionService
{
    Task<CaptureProtectionResult> EnableAsync(Window window);

    Task<CaptureProtectionResult> DisableAsync(Window window);

    CaptureProtectionResult GetStatus(Window window);

    bool IsSupportedOperatingSystem();
}
