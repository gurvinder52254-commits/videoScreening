namespace ScreenShareProtectedApp.Desktop.Security;

public sealed record CaptureProtectionResult(
    bool Success,
    DisplayAffinity RequestedAffinity,
    DisplayAffinity AppliedAffinity,
    int NativeErrorCode,
    string ErrorMessage,
    nint WindowHandle,
    DateTimeOffset Timestamp,
    string OperatingSystemVersion)
{
    public bool IsVerified => Success && RequestedAffinity == AppliedAffinity;

    public static CaptureProtectionResult Verified(
        DisplayAffinity requestedAffinity,
        DisplayAffinity appliedAffinity,
        nint windowHandle,
        string operatingSystemVersion)
    {
        return new CaptureProtectionResult(
            true,
            requestedAffinity,
            appliedAffinity,
            0,
            string.Empty,
            windowHandle,
            DateTimeOffset.UtcNow,
            operatingSystemVersion);
    }

    public static CaptureProtectionResult Failure(
        DisplayAffinity requestedAffinity,
        DisplayAffinity appliedAffinity,
        int nativeErrorCode,
        string errorMessage,
        nint windowHandle,
        string operatingSystemVersion)
    {
        return new CaptureProtectionResult(
            false,
            requestedAffinity,
            appliedAffinity,
            nativeErrorCode,
            errorMessage,
            windowHandle,
            DateTimeOffset.UtcNow,
            operatingSystemVersion);
    }
}
