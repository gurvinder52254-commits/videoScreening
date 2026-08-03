using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using ScreenShareProtectedApp.Desktop.Native;
using ScreenShareProtectedApp.Desktop.Services;

namespace ScreenShareProtectedApp.Desktop.Security;

public sealed class WindowsCaptureProtectionService : ICaptureProtectionService
{
    private readonly ILogger<WindowsCaptureProtectionService> _logger;
    private readonly OperatingSystemService _operatingSystemService;

    public WindowsCaptureProtectionService(
        ILogger<WindowsCaptureProtectionService> logger,
        OperatingSystemService operatingSystemService)
    {
        _logger = logger;
        _operatingSystemService = operatingSystemService;
    }

    public async Task<CaptureProtectionResult> EnableAsync(Window window)
    {
        return await ApplyAffinityAsync(window, DisplayAffinity.ExcludeFromCapture);
    }

    public async Task<CaptureProtectionResult> DisableAsync(Window window)
    {
        return await ApplyAffinityAsync(window, DisplayAffinity.None);
    }

    public CaptureProtectionResult GetStatus(Window window)
    {
        return TryReadStatus(window);
    }

    public bool IsSupportedOperatingSystem()
    {
        return _operatingSystemService.IsSupportedForExcludeFromCapture();
    }

    private async Task<CaptureProtectionResult> ApplyAffinityAsync(Window window, DisplayAffinity requestedAffinity)
    {
        if (window is null)
        {
            return CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                0,
                "A valid Window instance is required.",
                0,
                _operatingSystemService.GetCurrentInfo().DisplayVersion);
        }

        var osInfo = _operatingSystemService.GetCurrentInfo();
        if (requestedAffinity == DisplayAffinity.ExcludeFromCapture && !osInfo.SupportsExcludeFromCapture)
        {
            return CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                0,
                "WDA_EXCLUDEFROMCAPTURE requires Windows 10 version 2004 or later.",
                0,
                osInfo.DisplayVersion);
        }

        if (!await EnsureSourceInitializedAsync(window))
        {
            return CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                0,
                "The window source was not initialized before the protection timeout expired.",
                0,
                osInfo.DisplayVersion);
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                0,
                "The WPF window handle was not available.",
                0,
                osInfo.DisplayVersion);
        }

        if (!NativeMethods.IsWindow(handle))
        {
            return CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                0,
                "The window handle is not valid.",
                handle,
                osInfo.DisplayVersion);
        }

        var topLevelHandle = NativeMethods.GetAncestor(handle, NativeMethods.GA_ROOT);
        if (topLevelHandle != handle)
        {
            return CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                0,
                "SetWindowDisplayAffinity applies only to top-level windows owned by the current process.",
                handle,
                osInfo.DisplayVersion);
        }

        if (!IsDwmCompositionAvailable())
        {
            return CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                0,
                "Desktop Window Manager composition is not available for capture protection.",
                handle,
                osInfo.DisplayVersion);
        }

        var requestedValue = (uint)requestedAffinity;
        var setSucceeded = NativeMethods.SetWindowDisplayAffinity(handle, requestedValue);
        if (!setSucceeded)
        {
            var errorCode = Marshal.GetLastWin32Error();
            var failedResult = CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                errorCode,
                "SetWindowDisplayAffinity failed.",
                handle,
                osInfo.DisplayVersion);

            LogResult(window, failedResult);
            return failedResult;
        }

        if (!NativeMethods.GetWindowDisplayAffinity(handle, out var appliedValue))
        {
            var errorCode = Marshal.GetLastWin32Error();
            var failedResult = CaptureProtectionResult.Failure(
                requestedAffinity,
                DisplayAffinity.None,
                errorCode,
                "GetWindowDisplayAffinity verification failed.",
                handle,
                osInfo.DisplayVersion);

            LogResult(window, failedResult);
            return failedResult;
        }

        var appliedAffinity = Enum.IsDefined(typeof(DisplayAffinity), appliedValue)
            ? (DisplayAffinity)appliedValue
            : DisplayAffinity.None;

        var verified = appliedAffinity == requestedAffinity;
        var result = verified
            ? CaptureProtectionResult.Verified(requestedAffinity, appliedAffinity, handle, osInfo.DisplayVersion)
            : CaptureProtectionResult.Failure(
                requestedAffinity,
                appliedAffinity,
                0,
                "The applied display affinity did not match the requested value.",
                handle,
                osInfo.DisplayVersion);

        LogResult(window, result);
        return result;
    }

    private CaptureProtectionResult TryReadStatus(Window window)
    {
        var osInfo = _operatingSystemService.GetCurrentInfo();
        if (window is null)
        {
            return CaptureProtectionResult.Failure(
                DisplayAffinity.None,
                DisplayAffinity.None,
                0,
                "A valid Window instance is required.",
                0,
                osInfo.DisplayVersion);
        }

        var source = PresentationSource.FromVisual(window);
        if (source is null)
        {
            return CaptureProtectionResult.Failure(
                DisplayAffinity.None,
                DisplayAffinity.None,
                0,
                "The window source has not been initialized yet.",
                0,
                osInfo.DisplayVersion);
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return CaptureProtectionResult.Failure(
                DisplayAffinity.None,
                DisplayAffinity.None,
                0,
                "The WPF window handle was not available.",
                0,
                osInfo.DisplayVersion);
        }

        if (!NativeMethods.GetWindowDisplayAffinity(handle, out var appliedValue))
        {
            var errorCode = Marshal.GetLastWin32Error();
            return CaptureProtectionResult.Failure(
                DisplayAffinity.None,
                DisplayAffinity.None,
                errorCode,
                "GetWindowDisplayAffinity failed while reading the current status.",
                handle,
                osInfo.DisplayVersion);
        }

        var appliedAffinity = Enum.IsDefined(typeof(DisplayAffinity), appliedValue)
            ? (DisplayAffinity)appliedValue
            : DisplayAffinity.None;

        return CaptureProtectionResult.Verified(appliedAffinity, appliedAffinity, handle, osInfo.DisplayVersion);
    }

    private static async Task<bool> EnsureSourceInitializedAsync(Window window)
    {
        if (PresentationSource.FromVisual(window) is not null)
        {
            return true;
        }

        var completionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnSourceInitialized(object? sender, EventArgs args)
        {
            completionSource.TrySetResult();
        }

        window.SourceInitialized += OnSourceInitialized;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await completionSource.Task.WaitAsync(timeout.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            window.SourceInitialized -= OnSourceInitialized;
        }
    }

    private static bool IsDwmCompositionAvailable()
    {
        var result = NativeMethods.DwmIsCompositionEnabled(out var enabled);
        return result == 0 && enabled;
    }

    private void LogResult(Window window, CaptureProtectionResult result)
    {
        var windowType = window.GetType().Name;
        if (result.Success)
        {
            _logger.LogInformation(
                "Capture protection succeeded. WindowType={WindowType}, RequestedAffinity={RequestedAffinity}, AppliedAffinity={AppliedAffinity}, Handle=0x{Handle}, WindowsVersion={WindowsVersion}",
                windowType,
                result.RequestedAffinity,
                result.AppliedAffinity,
                result.WindowHandle.ToString("X"),
                result.OperatingSystemVersion);
        }
        else
        {
            _logger.LogWarning(
                "Capture protection failed. WindowType={WindowType}, RequestedAffinity={RequestedAffinity}, AppliedAffinity={AppliedAffinity}, Handle=0x{Handle}, NativeErrorCode={NativeErrorCode}, WindowsVersion={WindowsVersion}, Message={Message}",
                windowType,
                result.RequestedAffinity,
                result.AppliedAffinity,
                result.WindowHandle.ToString("X"),
                result.NativeErrorCode,
                result.OperatingSystemVersion,
                result.ErrorMessage);
        }
    }
}
