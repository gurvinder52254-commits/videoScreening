namespace ScreenShareProtectedApp.Desktop.Services;

public sealed record OperatingSystemInfo(
    bool IsWindows,
    Version Version,
    string FriendlyName,
    bool SupportsExcludeFromCapture,
    bool IsWindows10BeforeVersion2004,
    bool IsWindows11OrGreater,
    bool IsRemoteSession)
{
    public string DisplayVersion => $"{FriendlyName} ({Version})";

    public bool PreferredForProduction => IsWindows11OrGreater;

    public static OperatingSystemInfo Create(bool isWindows, Version version, bool isRemoteSession)
    {
        var supportsExcludeFromCapture = isWindows && version >= new Version(10, 0, 19041);
        var isWindows11OrGreater = isWindows && version >= new Version(10, 0, 22000);
        var isWindows10BeforeVersion2004 = isWindows && version.Major >= 10 && version < new Version(10, 0, 19041);

        var friendlyName = !isWindows
            ? "Unsupported operating system"
            : isWindows11OrGreater
                ? "Windows 11"
                : supportsExcludeFromCapture
                    ? "Windows 10 version 2004 or later"
                    : isWindows10BeforeVersion2004
                        ? "Windows 10 before version 2004"
                        : "Unsupported Windows version";

        return new OperatingSystemInfo(
            isWindows,
            version,
            friendlyName,
            supportsExcludeFromCapture,
            isWindows10BeforeVersion2004,
            isWindows11OrGreater,
            isRemoteSession);
    }
}
