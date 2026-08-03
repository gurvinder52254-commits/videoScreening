# Project Name

`ScreenShareProtectedApp`

# Product Objective

The current product objective is to keep protected application windows visible to the local user while excluding those windows from supported Windows screen-capture and screen-sharing paths that honor Windows display-affinity protection.

Consent-gated system-audio capture and live transcription are implemented. WASAPI loopback capture, in-memory normalization to mono 16 kHz PCM, a pluggable realtime transcription provider (offline Vosk, Windows speech, Groq speech-to-text, or a development fake), and Groq-backed answer suggestions for detected client questions all exist in the current repository. Microphone capture of the local user's own voice is still not implemented: loopback captures only what the selected output device renders.

# Existing Project Structure

## Existing

- `ScreenShareProtectedApp.sln`
- `Directory.Build.props`
- `NuGet.Config`
- `README.md`
- `src/ScreenShareProtectedApp.Desktop/`
- `src/ScreenShareProtectedApp.Desktop/Configuration/`
- `src/ScreenShareProtectedApp.Desktop/Converters/`
- `src/ScreenShareProtectedApp.Desktop/Logging/`
- `src/ScreenShareProtectedApp.Desktop/Native/`
- `src/ScreenShareProtectedApp.Desktop/Security/`
- `src/ScreenShareProtectedApp.Desktop/Services/`
- `src/ScreenShareProtectedApp.Desktop/ViewModels/`
- `src/ScreenShareProtectedApp.Desktop/Views/`
- `tests/ScreenShareProtectedApp.Tests/`
- `docs/ArchitectureAndDelivery.md`
- `docs/ManualTestMatrix.md`

Important existing files:

- `src/ScreenShareProtectedApp.Desktop/ScreenShareProtectedApp.Desktop.csproj`
- `src/ScreenShareProtectedApp.Desktop/App.xaml`
- `src/ScreenShareProtectedApp.Desktop/App.xaml.cs`
- `src/ScreenShareProtectedApp.Desktop/MainWindow.xaml`
- `src/ScreenShareProtectedApp.Desktop/MainWindow.xaml.cs`
- `src/ScreenShareProtectedApp.Desktop/app.manifest`
- `src/ScreenShareProtectedApp.Desktop/appsettings.json`
- `src/ScreenShareProtectedApp.Desktop/Native/NativeMethods.cs`
- `src/ScreenShareProtectedApp.Desktop/Security/ICaptureProtectionService.cs`
- `src/ScreenShareProtectedApp.Desktop/Security/WindowsCaptureProtectionService.cs`
- `src/ScreenShareProtectedApp.Desktop/Security/CaptureProtectionResult.cs`
- `src/ScreenShareProtectedApp.Desktop/Security/CaptureProtectedWindow.cs`
- `src/ScreenShareProtectedApp.Desktop/Services/OperatingSystemService.cs`
- `src/ScreenShareProtectedApp.Desktop/Services/WindowManager.cs`
- `src/ScreenShareProtectedApp.Desktop/Views/ProtectedSecondaryWindow.xaml`
- `src/ScreenShareProtectedApp.Desktop/Views/UnprotectedTestWindow.xaml`
- `tests/ScreenShareProtectedApp.Tests/CaptureProtectionResultTests.cs`
- `tests/ScreenShareProtectedApp.Tests/MainViewModelTests.cs`
- `tests/ScreenShareProtectedApp.Tests/OperatingSystemInfoTests.cs`

## Planned

- Future microphone service
- Future loopback-audio service
- Future consent service
- Future transcription workflow
- Production packaging and update pipeline

# Confirmed Technology

- Language: C#
- UI framework: WPF
- Target framework: `net8.0-windows10.0.19041.0`
- Architecture: WPF desktop application with MVVM-style view models, service classes, and code-behind for window events
- Dependency injection: `Microsoft.Extensions.Hosting` with registrations in `Configuration/AppHostExtensions.cs`
- Logging: `Microsoft.Extensions.Logging`, Debug provider, Windows Event Log provider, and a custom rolling file logger
- Native interoperability: P/Invoke in `Native/NativeMethods.cs`
- Platform target: Windows desktop, `AnyCPU;x64;ARM64`
- Minimum Windows version: Windows 10 version 2004 / build 19041, as indicated by the target framework and operating-system checks
- Packaging: Not yet decided

# Capture-Protection Design

The current design uses:

- `SetWindowDisplayAffinity`
- `GetWindowDisplayAffinity`
- `WDA_EXCLUDEFROMCAPTURE`

Protected-window lifecycle in the current codebase:

1. A protected window starts in a neutral state.
2. `CaptureProtectedWindow` hooks `SourceInitialized`.
3. `WindowsCaptureProtectionService` waits for source initialization if needed.
4. The service gets the native `HWND` with `WindowInteropHelper`.
5. The handle is validated with `IsWindow` and `GetAncestor(..., GA_ROOT)`.
6. The service checks DWM composition availability.
7. `SetWindowDisplayAffinity` is called with `WDA_EXCLUDEFROMCAPTURE`.
8. The result is verified with `GetWindowDisplayAffinity`.
9. Sensitive content is shown only after verification succeeds.
10. On failure, the window stays in a safe fail-closed state.

Each protected top-level window must be protected independently. The current repository already reflects that by protecting both the main window and the protected secondary window separately.

# Expected Behavior

The intended behavior is that the local user sees the application normally while supported capture and screen-sharing paths that respect Windows display-affinity protection omit or blank the protected window.

Third-party behavior is not guaranteed by the current repository and must be tested against the exact capture application version, capture backend, and capture mode.

# Known Limitations

Current limitations that remain applicable:

- External cameras
- Mobile phones recording the monitor
- HDMI capture cards
- Kernel-level capture
- Driver-level capture
- Modified or malicious capture applications
- Process injection
- API hooking
- Hypervisor-level capture
- Unsupported remote-desktop capture
- Any capture path that ignores Windows display affinity

# Existing Components

Existing capture-protection components:

- `Native/NativeMethods.cs`
- `Security/DisplayAffinity.cs`
- `Security/ICaptureProtectionService.cs`
- `Security/WindowsCaptureProtectionService.cs`
- `Security/CaptureProtectionResult.cs`
- `Security/CaptureProtectedWindow.cs`
- `Services/OperatingSystemService.cs`
- `Services/OperatingSystemInfo.cs`

Existing UI components:

- `MainWindow`
- `Views/ProtectedSecondaryWindow`
- `Views/UnprotectedTestWindow`
- `ViewModels/MainViewModel`
- `ViewModels/ProtectedSecondaryWindowViewModel`
- `ViewModels/ViewModelBase`

Existing logging and configuration components:

- `Logging/LoggingExtensions.cs`
- `Logging/RollingFileLogger.cs`
- `Logging/RollingFileLoggerProvider.cs`
- `Logging/RollingFileLoggerOptions.cs`
- `Configuration/AppHostExtensions.cs`
- `Configuration/ApplicationOptions.cs`
- `Configuration/AppMode.cs`
- `Configuration/SessionContext.cs`

Existing testing components:

- `tests/ScreenShareProtectedApp.Tests/CaptureProtectionResultTests.cs`
- `tests/ScreenShareProtectedApp.Tests/MainViewModelTests.cs`
- `tests/ScreenShareProtectedApp.Tests/OperatingSystemInfoTests.cs`

# Planned Components

Components that are sensible future additions but are not present today:

- Microphone capture service
- Loopback or caller-audio capture service
- Audio-consent service
- Transcription orchestration service
- Secure credential or token storage abstraction for future backend integrations

# Security Principles

- Fail closed
- Least privilege
- Secure storage
- No secrets in source
- HTTPS
- Server-side authorization
- No sensitive logs
- Signed production builds
- Explicit audio consent

# Development Behavior

Current development-oriented behavior includes:

- Development mode in `appsettings.json`
- Ability to disable protection in development
- Ability to open an intentionally unprotected test window
- Display of current affinity status
- Display of native error code information in the UI
- Recheck and retry flows for capture protection

# Production Behavior

Production behavior should require:

- Automatic capture protection
- No disable option
- Safe error handling
- Signed builds
- Secure update delivery
- No sensitive content before capture-protection verification

# Definition of Done

A feature is done when:

- The project builds
- Tests pass where applicable
- Sensitive content fails safely
- Logs contain no confidential content
- Manual verification is documented
- Documentation reflects architecture changes
- Third-party behavior is not presented as guaranteed without testing
