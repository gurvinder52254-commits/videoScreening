using ScreenShareProtectedApp.Desktop.Native;

namespace ScreenShareProtectedApp.Desktop.Services;

public sealed class OperatingSystemService
{
    public OperatingSystemInfo GetCurrentInfo()
    {
        var version = NativeMethods.TryGetRealVersion(out var realVersion)
            ? realVersion
            : Environment.OSVersion.Version;

        return OperatingSystemInfo.Create(
            OperatingSystem.IsWindows(),
            version,
            IsRemoteSession());
    }

    public bool IsSupportedForExcludeFromCapture()
    {
        return OperatingSystem.IsWindows() && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);
    }

    public bool IsRemoteSession()
    {
        return OperatingSystem.IsWindows() && NativeMethods.GetSystemMetrics(NativeMethods.SM_REMOTESESSION) != 0;
    }

    public string GetSupportMessage()
    {
        var info = GetCurrentInfo();

        if (!info.IsWindows)
        {
            return "This proof of concept supports Windows only.";
        }

        if (info.IsWindows10BeforeVersion2004)
        {
            return "WDA_EXCLUDEFROMCAPTURE requires Windows 10 version 2004 or later. Earlier versions can behave like WDA_MONITOR.";
        }

        if (info.SupportsExcludeFromCapture)
        {
            return info.IsWindows11OrGreater
                ? "Windows 11 is the preferred production platform for this proof of concept."
                : "Supported. Windows 11 remains the preferred production platform.";
        }

        return "Unsupported Windows version.";
    }
}
