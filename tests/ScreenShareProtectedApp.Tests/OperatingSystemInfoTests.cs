using ScreenShareProtectedApp.Desktop.Services;

namespace ScreenShareProtectedApp.Tests;

public sealed class OperatingSystemInfoTests
{
    [Fact]
    public void Windows10Version2004OrLater_IsSupportedForExcludeFromCapture()
    {
        var info = OperatingSystemInfo.Create(
            isWindows: true,
            version: new Version(10, 0, 19041, 0),
            isRemoteSession: false);

        Assert.True(info.SupportsExcludeFromCapture);
        Assert.False(info.IsWindows10BeforeVersion2004);
        Assert.False(info.IsWindows11OrGreater);
    }

    [Fact]
    public void Windows11_IsPreferredForProduction()
    {
        var info = OperatingSystemInfo.Create(
            isWindows: true,
            version: new Version(10, 0, 22621, 0),
            isRemoteSession: false);

        Assert.True(info.SupportsExcludeFromCapture);
        Assert.True(info.IsWindows11OrGreater);
        Assert.True(info.PreferredForProduction);
        Assert.Equal("Windows 11", info.FriendlyName);
    }

    [Fact]
    public void Windows10BeforeVersion2004_IsNotSupportedForExcludeFromCapture()
    {
        var info = OperatingSystemInfo.Create(
            isWindows: true,
            version: new Version(10, 0, 18363, 0),
            isRemoteSession: false);

        Assert.False(info.SupportsExcludeFromCapture);
        Assert.True(info.IsWindows10BeforeVersion2004);
    }
}
