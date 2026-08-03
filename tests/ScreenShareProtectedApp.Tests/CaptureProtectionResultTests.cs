using ScreenShareProtectedApp.Desktop.Security;

namespace ScreenShareProtectedApp.Tests;

public sealed class CaptureProtectionResultTests
{
    [Fact]
    public void Verified_Result_IsSuccessfulAndVerified()
    {
        var result = CaptureProtectionResult.Verified(
            DisplayAffinity.ExcludeFromCapture,
            DisplayAffinity.ExcludeFromCapture,
            0x1234,
            "Windows 11 (10.0.22621.0)");

        Assert.True(result.Success);
        Assert.True(result.IsVerified);
        Assert.Equal(DisplayAffinity.ExcludeFromCapture, result.RequestedAffinity);
        Assert.Equal(DisplayAffinity.ExcludeFromCapture, result.AppliedAffinity);
        Assert.Equal(0, result.NativeErrorCode);
    }

    [Fact]
    public void Failure_Result_CapturesNativeErrorAndMessage()
    {
        var result = CaptureProtectionResult.Failure(
            DisplayAffinity.ExcludeFromCapture,
            DisplayAffinity.None,
            5,
            "SetWindowDisplayAffinity failed.",
            0x5678,
            "Windows 10 version 2004 or later (10.0.19045.0)");

        Assert.False(result.Success);
        Assert.False(result.IsVerified);
        Assert.Equal(5, result.NativeErrorCode);
        Assert.Equal("SetWindowDisplayAffinity failed.", result.ErrorMessage);
        Assert.Equal((nint)0x5678, result.WindowHandle);
    }
}
