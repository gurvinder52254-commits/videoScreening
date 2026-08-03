# Executive summary

`ScreenShareProtectedApp` is a WPF proof of concept that applies `SetWindowDisplayAffinity(..., WDA_EXCLUDEFROMCAPTURE)` to each protected top-level window and keeps protected content hidden until that setting is both applied and verified with `GetWindowDisplayAffinity`.

The implementation follows a fail-closed model:

- Protected content is not shown during startup.
- `SourceInitialized` is used so the native `HWND` exists before applying protection.
- The protection service validates the handle, checks top-level window ancestry, applies the affinity, verifies it, and returns a structured result instead of throwing unhandled exceptions.
- If protection fails, the window switches to a safe error screen and does not reveal protected content.

# Technology recommendation

- Programming language: C#
- Runtime: .NET 8
- UI framework: WPF
- Architectural style: MVVM with host-based dependency injection
- Hosting: `Microsoft.Extensions.Hosting`
- Logging: `Microsoft.Extensions.Logging` plus a rolling local file provider
- Minimum Windows version for `WDA_EXCLUDEFROMCAPTURE`: Windows 10 version 2004 (build 19041)
- Preferred production operating system: Windows 11

Why WPF:

- Mature Windows-only desktop stack.
- Direct Win32 interop through `WindowInteropHelper`.
- Faster and lower-risk for this requirement than raw Win32 or C++.
- Uses the same native API as any other desktop stack, so Electron, Python, and .NET MAUI do not provide stronger protection by themselves.

# Security premise and limitations

Confirmed Windows behavior:

- `SetWindowDisplayAffinity` controls where a protected window can be displayed.
- `WDA_EXCLUDEFROMCAPTURE` is supported starting in Windows 10 version 2004.
- On earlier Windows versions, `WDA_EXCLUDEFROMCAPTURE` behaves like `WDA_MONITOR`.
- The API applies to a top-level window owned by the current process.
- The feature works only when Desktop Window Manager composition is active.

Expected application-specific behavior:

- Zoom, Teams, Google Meet, Snipping Tool, Game Bar, and similar apps that respect Windows display-affinity protection should omit or blank the protected windows.
- Secondary protected windows behave the same way only if they independently apply protection.

Behavior requiring testing:

- Exact behavior in Zoom, Teams, Google Meet, OBS, browser-based capture flows, and multi-monitor capture paths.
- Differences between capture backends, graphics drivers, and remote-session environments.

Unsupported or bypassable scenarios:

- External cameras
- Mobile phones filming the screen
- HDMI capture cards
- Kernel-level capture
- Driver-level capture
- Hypervisor-level capture
- Modified capture software
- Malicious software
- Remote desktop systems that ignore display affinity
- Any capture mechanism that does not respect Windows display-affinity protection

# Solution architecture

Key runtime pieces:

- [`App.xaml`](../src/ScreenShareProtectedApp.Desktop/App.xaml) and [`App.xaml.cs`](../src/ScreenShareProtectedApp.Desktop/App.xaml.cs): WPF startup, host creation, configuration, and DI bootstrapping.
- [`Configuration/AppHostExtensions.cs`](../src/ScreenShareProtectedApp.Desktop/Configuration/AppHostExtensions.cs): service registration.
- [`Configuration/SystemAudioTranscriptionOptions.cs`](../src/ScreenShareProtectedApp.Desktop/Configuration/SystemAudioTranscriptionOptions.cs): bounded-queue, reconnect, silence, and normalized-format settings for loopback transcription.
- [`Native/NativeMethods.cs`](../src/ScreenShareProtectedApp.Desktop/Native/NativeMethods.cs): user32, dwmapi, kernel32, and ntdll interop.
- [`Security/WindowsCaptureProtectionService.cs`](../src/ScreenShareProtectedApp.Desktop/Security/WindowsCaptureProtectionService.cs): fail-closed protection logic.
- [`Security/CaptureProtectedWindow.cs`](../src/ScreenShareProtectedApp.Desktop/Security/CaptureProtectedWindow.cs): reusable protected-window base class.
- [`MainWindow.xaml`](../src/ScreenShareProtectedApp.Desktop/MainWindow.xaml) and [`MainWindow.xaml.cs`](../src/ScreenShareProtectedApp.Desktop/MainWindow.xaml.cs): neutral startup screen, protected content, development buttons, and watermarking.
- [`Views/ProtectedSecondaryWindow.xaml`](../src/ScreenShareProtectedApp.Desktop/Views/ProtectedSecondaryWindow.xaml): independent protection for secondary top-level windows.
- [`Views/UnprotectedTestWindow.xaml`](../src/ScreenShareProtectedApp.Desktop/Views/UnprotectedTestWindow.xaml): intentional comparison window for manual testing.

System-audio transcription pieces:

- [`Audio/Devices/WindowsAudioDeviceService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Devices/WindowsAudioDeviceService.cs): enumerates active render endpoints and resolves the current default output device.
- [`Audio/Capture/WasapiLoopbackCaptureService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Capture/WasapiLoopbackCaptureService.cs): WASAPI loopback capture for the selected Windows output device, including headphones and other render endpoints.
- [`Audio/Capture/AudioFormatNormalizer.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Capture/AudioFormatNormalizer.cs): in-memory normalization to mono 16 kHz PCM without temporary audio files.
- [`Audio/SystemAudioTranscriptionService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/SystemAudioTranscriptionService.cs): bounded queue, capture-chunk aggregation, reconnect handling, provider orchestration, and status propagation to the UI.
- [`Audio/Transcription/IRealtimeTranscriptionService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Transcription/IRealtimeTranscriptionService.cs): provider-independent streaming speech contract.
- [`Audio/Transcription/ProducerConsumerAudioStream.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Transcription/ProducerConsumerAudioStream.cs): blocking in-memory PCM stream that decouples the loopback queue from the recognizer input.
- [`Audio/Transcription/VoskRealtimeTranscriptionService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Transcription/VoskRealtimeTranscriptionService.cs): local offline speech-recognition provider that consumes the normalized loopback stream, loads a configured Vosk model from disk, and emits partial and final transcript events. The default runtime profile uses the smaller English model to keep the desktop app responsive on modest hardware.
- [`Audio/Transcription/SystemSpeechRealtimeTranscriptionService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Transcription/SystemSpeechRealtimeTranscriptionService.cs): optional Windows speech-recognition provider retained for explicit configuration and comparison.
- [`Audio/Transcription/FakeRealtimeTranscriptionService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Transcription/FakeRealtimeTranscriptionService.cs): explicit development fallback when `SystemAudioTranscription:Provider` is set to `FakeDevelopment`.
- [`Audio/Transcription/GroqWhisperRealtimeTranscriptionService.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Transcription/GroqWhisperRealtimeTranscriptionService.cs): hosted speech-to-text provider selected by `SystemAudioTranscription:Provider = GroqWhisper`. Groq exposes speech-to-text as a request/response endpoint rather than a socket, so audio is batched into windows that are cut at a detected pause where possible and at a hard ceiling otherwise. Windows containing only silence are discarded instead of billed. This provider emits final segments only; a completed window is already a settled result, so there is no partial stage.
- [`Audio/Transcription/PcmWavWriter.cs`](../src/ScreenShareProtectedApp.Desktop/Audio/Transcription/PcmWavWriter.cs): wraps normalized PCM in a RIFF container for providers that require a container format, and computes peak amplitude for silence decisions.

Silence handling:

A recognizer closes an utterance when it observes a pause. Discarding every silent chunk therefore prevented any final transcript segment from being emitted until the session was stopped, leaving only an ever-growing partial string on screen. `SystemAudioTranscription:MaxTrailingSilenceChunks` now forwards a bounded run of silent chunks after speech so the pause signal survives, then drops silence until audio resumes so an idle call costs nothing.

Client-question answer assistance:

- [`Assistance/QuestionDetector.cs`](../src/ScreenShareProtectedApp.Desktop/Assistance/QuestionDetector.cs): heuristic question detection over final transcript segments. Speech-to-text punctuation is unreliable, so a trailing question mark is only one of several signals alongside leading interrogatives and common interviewer phrasings; the last sentence is evaluated first because filler usually precedes the question.
- [`Assistance/GroqAnswerGenerationService.cs`](../src/ScreenShareProtectedApp.Desktop/Assistance/GroqAnswerGenerationService.cs): Groq chat-completions client that returns short bullet answers, with retry for transient status codes and no retry for authentication failures.
- [`Assistance/ClientQuestionAnswerCoordinator.cs`](../src/ScreenShareProtectedApp.Desktop/Assistance/ClientQuestionAnswerCoordinator.cs): watches final transcript segments, detects questions, supersedes any in-flight request when a newer question arrives, and resets context when a new capture session starts.
- [`Configuration/GroqOptions.cs`](../src/ScreenShareProtectedApp.Desktop/Configuration/GroqOptions.cs): endpoint, model, prompt, window, and retry settings.

The Groq API key must never be committed. Supply it through the `SCREENSHAREPROTECTEDAPP_Groq__ApiKey` environment variable or an untracked local settings file. When the key is absent and `Groq:FallbackToOfflineWhenApiKeyMissing` is `true`, transcription falls back to the offline recognizer with a logged warning, the active provider name shown in the UI changes accordingly, and answer generation reports itself as unconfigured rather than failing silently.

Suggested answers and detected questions are held in memory inside the capture-protected window only. Neither is written to disk, and neither appears in logs.

WPF hierarchy notes:

- Child controls inside a protected WPF window do not need separate protection because they are not top-level windows.
- WPF `Popup` controls can create separate top-level windows and must be reviewed separately.
- Detached windows, dialogs, and tool windows each need their own protection call.
- System-owned dialogs are outside the application process and are not protected by this API.

# Visual Studio project-creation steps

1. Install Visual Studio 2022 or Build Tools with the .NET 8 desktop workload.
2. Open [`ScreenShareProtectedApp.sln`](../ScreenShareProtectedApp.sln).
3. Restore NuGet packages.
4. Build `ScreenShareProtectedApp.Desktop` for `x64`.
5. Run the application on Windows 10 version 2004 or later, preferably Windows 11.
6. Use the development buttons to compare protected versus intentionally unprotected windows.

# Required NuGet packages

Desktop project:

- `Microsoft.Extensions.Hosting` `8.0.1`
- `Microsoft.Extensions.Http` `8.0.1`
- `Microsoft.Extensions.Logging.Debug` `8.0.1`
- `Microsoft.Extensions.Logging.EventLog` `8.0.1`
- `Microsoft.Extensions.Options.ConfigurationExtensions` `8.0.0`
- `NAudio` `2.2.1`
- `System.Speech` `10.0.10`
- `Vosk` `0.3.38`

Test project:

- `Microsoft.NET.Test.Sdk` `17.11.1`
- `xunit` `2.9.0`
- `xunit.runner.visualstudio` `2.8.2`
- `coverlet.collector` `6.0.2`

# Complete source code for every required file

The full source is present in the repository. The primary required files are:

- [`App.xaml`](../src/ScreenShareProtectedApp.Desktop/App.xaml)
- [`App.xaml.cs`](../src/ScreenShareProtectedApp.Desktop/App.xaml.cs)
- [`MainWindow.xaml`](../src/ScreenShareProtectedApp.Desktop/MainWindow.xaml)
- [`MainWindow.xaml.cs`](../src/ScreenShareProtectedApp.Desktop/MainWindow.xaml.cs)
- [`ViewModels/MainViewModel.cs`](../src/ScreenShareProtectedApp.Desktop/ViewModels/MainViewModel.cs)
- [`Native/NativeMethods.cs`](../src/ScreenShareProtectedApp.Desktop/Native/NativeMethods.cs)
- [`Security/DisplayAffinity.cs`](../src/ScreenShareProtectedApp.Desktop/Security/DisplayAffinity.cs)
- [`Security/ICaptureProtectionService.cs`](../src/ScreenShareProtectedApp.Desktop/Security/ICaptureProtectionService.cs)
- [`Security/WindowsCaptureProtectionService.cs`](../src/ScreenShareProtectedApp.Desktop/Security/WindowsCaptureProtectionService.cs)
- [`Security/CaptureProtectionResult.cs`](../src/ScreenShareProtectedApp.Desktop/Security/CaptureProtectionResult.cs)
- [`Security/CaptureProtectedWindow.cs`](../src/ScreenShareProtectedApp.Desktop/Security/CaptureProtectedWindow.cs)
- [`Services/OperatingSystemService.cs`](../src/ScreenShareProtectedApp.Desktop/Services/OperatingSystemService.cs)
- [`Logging/LoggingExtensions.cs`](../src/ScreenShareProtectedApp.Desktop/Logging/LoggingExtensions.cs)
- [`Configuration/AppHostExtensions.cs`](../src/ScreenShareProtectedApp.Desktop/Configuration/AppHostExtensions.cs)

# Explanation of SetWindowDisplayAffinity

`SetWindowDisplayAffinity(HWND, DWORD)` tells Windows where the content of a top-level window owned by the current process can be displayed. For this proof of concept, the requested value is `WDA_EXCLUDEFROMCAPTURE` for protected windows.

# Explanation of WDA_NONE

`WDA_NONE` removes display-affinity restrictions. The proof of concept exposes this only in development mode to support manual comparison testing. It must not be user-accessible in production.

# Explanation of WDA_MONITOR

`WDA_MONITOR` allows content to be displayed only on a physical monitor and appear without content elsewhere. It is weaker than `WDA_EXCLUDEFROMCAPTURE` and is also the fallback behavior on older Windows versions where `WDA_EXCLUDEFROMCAPTURE` is not supported.

# Explanation of WDA_EXCLUDEFROMCAPTURE

`WDA_EXCLUDEFROMCAPTURE` is the recommended value for this scenario. The window remains visible to the local user on the monitor but is expected to be omitted from supported screen-capture paths that honor the Windows API.

# Operating-system compatibility

The application does not rely on `Environment.OSVersion` alone. It uses:

- `OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)` for feature gating
- `RtlGetVersion` for friendly version reporting

Compatibility rules:

- Windows 10 before version 2004: warn or block, because `WDA_EXCLUDEFROMCAPTURE` is not supported and can behave like `WDA_MONITOR`
- Windows 10 version 2004 or later: supported
- Windows 11: supported and preferred

# Fail-closed implementation

The fail-closed path is implemented in [`Security/WindowsCaptureProtectionService.cs`](../src/ScreenShareProtectedApp.Desktop/Security/WindowsCaptureProtectionService.cs):

1. Wait for `SourceInitialized`.
2. Retrieve `HWND` with `WindowInteropHelper`.
3. Validate the handle with `IsWindow`.
4. Validate top-level ancestry with `GetAncestor(..., GA_ROOT)`.
5. Confirm DWM composition is active.
6. Call `SetWindowDisplayAffinity`.
7. Verify with `GetWindowDisplayAffinity`.
8. Reveal sensitive content only when verification succeeds.
9. Otherwise keep content hidden and show the safe error screen.

# Secondary-window protection

`SetWindowDisplayAffinity` does not automatically cascade to other top-level windows. This repository addresses that with the reusable [`CaptureProtectedWindow`](../src/ScreenShareProtectedApp.Desktop/Security/CaptureProtectedWindow.cs) base class and the separately protected [`ProtectedSecondaryWindow`](../src/ScreenShareProtectedApp.Desktop/Views/ProtectedSecondaryWindow.xaml).

# Logging and error handling

Implemented behavior:

- Structured logging through `Microsoft.Extensions.Logging`
- Rolling local log files under `%LocalAppData%\ScreenShareProtectedApp\Logs`
- Optional Windows Event Log provider
- Non-sensitive event data only

Logged:

- Application startup
- Window type
- Requested affinity
- Applied affinity
- Native error code
- Windows version

Not logged:

- Protected sample text contents
- User documents
- Clipboard contents
- Tokens, passwords, keys, or raw backend payloads

# Security controls

Implemented controls:

- Fail-closed window startup
- Per-window protection
- Explicit user-controlled start and stop for system-audio transcription
- Visible listening indicator and selected-output-device display while loopback capture is active
- In-memory only transcript handling with no raw-audio file output
- Bounded audio queue to avoid unbounded memory growth when transcription falls behind
- Development-only disable button
- Optional clipboard blocking
- Dynamic in-app watermark for deterrence and traceability
- Normal-user execution model with no administrator requirement

Recommended but not embedded in this proof of concept:

- DPAPI or Credential Manager for secrets
- OAuth 2.0 or OpenID Connect for backend access
- Server-side authorization for every protected action
- Separate controls for print, export, and backend extraction

# Packaging and code signing

Recommended packaging:

- MSIX for production distribution
- `x64` as the default production build
- Optional `ARM64` package for supported devices

Recommended signing path:

- Local testing: self-signed certificate
- Enterprise production: Azure Trusted Signing / Azure Artifact Signing, or an enterprise/publicly trusted code-signing certificate
- Microsoft Store distribution: store-managed signing if published there

Enterprise deployment options:

- Microsoft Intune
- Private MSIX distribution
- Group Policy only where appropriate for enterprise package or App Installer hosting

# Auto-update strategy

Recommended update path:

- MSIX App Installer updates over HTTPS
- Signature verification required
- No unsigned downgrade path
- No update credentials stored in the client

If silent or blocking update prompts are required, use an `.appinstaller` file schema that supports those settings and validate the final deployment behavior on the target Windows build.

# Manual test plan

Use the detailed matrix in [`ManualTestMatrix.md`](./ManualTestMatrix.md). Always test with synthetic or sample data. Never capture real confidential content while validating the protection behavior.

# Detailed test matrix

See [`ManualTestMatrix.md`](./ManualTestMatrix.md) for step-by-step coverage across:

- Snipping Tool and Windows screenshot flows
- Zoom
- Microsoft Teams
- Google Meet in Edge and Chrome
- OBS Studio backends
- System-audio transcription through speakers or headphones
- System-audio transcription during device changes and no-audio periods
- Multi-monitor behavior
- Remote and virtualized environments

# Production-readiness checklist

- Confirm all protected windows inherit `CaptureProtectedWindow` or equivalent behavior.
- Remove the disable-protection control from production builds.
- Validate protection on the exact Windows build, GPU stack, and conferencing app versions used in production.
- Package with MSIX and sign every executable, DLL, and package.
- Route updates through HTTPS and signed packages only.
- Store secrets with DPAPI, Credential Manager, or a comparable Windows-backed mechanism.
- Keep logging privacy-safe and disable verbose diagnostics in production.
- Document limitations in user-facing help and administrative rollout notes.

# Known limitations

- This is not a guarantee against all forms of recording.
- Behavior varies across third-party capture applications and their selected capture backend.
- Browser tab sharing is different from sharing the desktop or a native window.
- Remote, virtual, and host-level capture paths must be treated as environment-specific.

# Final recommendation

Recommended stack:

Programming language:
C#

UI framework:
WPF

Runtime:
.NET 8

Minimum Windows version:
Windows 10 version 2004 (build 19041)

Preferred Windows version:
Windows 11

Native API:
SetWindowDisplayAffinity

Capture-protection flag:
WDA_EXCLUDEFROMCAPTURE

Installer:
MSIX

Auto-update method:
MSIX App Installer updates over HTTPS

Code-signing approach:
Self-signed certificate for local testing, Azure Trusted Signing or a trusted enterprise/public CA certificate for production

Expected protection:
Exclusion from supported Windows capture and screen-sharing paths that respect display-affinity protection

Fail-closed behavior:
Protected content remains hidden unless affinity application and verification both succeed

Known limitations:
Not effective against external cameras, malicious or modified capture tooling, driver or kernel capture, hardware capture devices, or systems that ignore display-affinity protection

Proof-of-concept steps:
Build the solution, run on Windows 10 version 2004 or later, verify main and secondary protected windows, compare against the intentionally unprotected test window, and execute the manual matrix with second-device validation for conferencing tools

Production-readiness checklist:
Sign the binaries, remove development-only controls, validate exact target environments, enforce secure secret storage, and ship only through signed MSIX-based distribution and update channels

# Official Microsoft references

- SetWindowDisplayAffinity: https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity
- GetWindowDisplayAffinity: https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getwindowdisplayaffinity
- DwmIsCompositionEnabled: https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmiscompositionenabled
- Window.SourceInitialized: https://learn.microsoft.com/en-us/dotnet/api/system.windows.window.sourceinitialized
- WindowInteropHelper: https://learn.microsoft.com/en-us/dotnet/api/system.windows.interop.windowinterophelper
- OperatingSystem.IsWindowsVersionAtLeast: https://learn.microsoft.com/en-us/dotnet/api/system.operatingsystem.iswindowsversionatleast
- Version helper APIs: https://learn.microsoft.com/en-us/windows/win32/sysinfo/version-helper-apis
- App Installer overview: https://learn.microsoft.com/en-us/windows/msix/app-installer/app-installer-file-overview
- App Installer auto-update and repair: https://learn.microsoft.com/en-us/windows/msix/app-installer/auto-update-and-repair--overview
- Sign an MSIX package: https://learn.microsoft.com/en-us/windows/msix/package/signing-package-overview
- Sign your MSIX package end-to-end: https://learn.microsoft.com/en-us/windows/msix/package/sign-msix-package-guide
