# Project

`ScreenShareProtectedApp` is a Windows desktop application focused on keeping its own protected windows visible to the local user while excluding those windows from supported Windows screen-capture and screen-sharing methods that respect display-affinity protection.

This repository covers screen-capture protection plus consent-gated system-audio transcription and answer assistance. Microphone capture of the local user's own voice remains unimplemented and must not be treated as already present: WASAPI loopback captures only audio rendered to the selected output device.

# Required Context

Future agents must:

1. Read `AGENTS.md`.
2. Read `PROJECT_CONTEXT.md`.
3. Inspect the existing source files relevant to the task before changing anything.
4. Read `CURRENT_TASK.md` only if it exists.
5. Avoid regenerating unchanged files.
6. Make the smallest secure change needed.

# Existing Technology Stack

- Programming language: C#
- UI framework: WPF
- Target framework: `net8.0-windows10.0.19041.0`
- Architecture: WPF application with MVVM-style view models, code-behind event handlers, and service-based composition through `Microsoft.Extensions.Hosting`
- Dependency-injection approach: `Host.CreateDefaultBuilder()` with registrations in `Configuration/AppHostExtensions.cs`
- Logging approach: `Microsoft.Extensions.Logging` with configuration binding, Debug logging, Windows Event Log logging on Windows, and a custom rolling file logger provider
- Native interoperability approach: P/Invoke through `Native/NativeMethods.cs`
- Target platform: Windows desktop, `AnyCPU;x64;ARM64`, running as `asInvoker`
- Packaging approach: Not yet decided

# Screen-Capture Protection Rules

Future changes must preserve these rules:

- Use `SetWindowDisplayAffinity`, `GetWindowDisplayAffinity`, and `WDA_EXCLUDEFROMCAPTURE`.
- `WDA_EXCLUDEFROMCAPTURE` is `0x00000011`.
- For WPF windows, retrieve the top-level `HWND` by using `WindowInteropHelper`.
- Protected windows must begin with only neutral, non-sensitive content.
- Apply protection during `SourceInitialized` or `OnSourceInitialized`, not after sensitive content has already been shown.
- Validate that the native window handle exists and is a valid top-level window for the current process.
- Check the Boolean return value from `SetWindowDisplayAffinity`.
- On failure, retrieve the native error code with `Marshal.GetLastWin32Error()`.
- Verify the applied value with `GetWindowDisplayAffinity`.
- Reveal sensitive content only after verification confirms `WDA_EXCLUDEFROMCAPTURE`.
- Fail closed when protection cannot be applied or verified.
- Protect each top-level window independently. Do not assume protecting the main window also protects secondary windows, popups, detached windows, or other top-level UI surfaces.

Required wording:

`This application window is excluded from supported Windows screen-capture and screen-sharing methods.`

Prohibited wording:

- Do not claim the application can never be captured.
- Do not present third-party capture behavior as guaranteed without testing.

Known limitation categories that must stay documented:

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

Zoom, Teams, Google Meet, OBS, and similar tools must be validated against the exact application version and capture mode in use.

# Future Audio Rules

Any future audio feature must:

- Require explicit user initiation
- Show a permanent listening, recording, or transcription indicator while active
- Provide a visible `Stop` action
- Avoid hidden or silent listening
- Keep microphone and caller audio separate where practical
- Avoid saving audio unless explicitly enabled
- Respect consent and privacy requirements

# Security Requirements

Future work must preserve these security requirements:

- Fail closed for protected data
- Use least privilege
- Do not store secrets in source code
- Do not log passwords, tokens, protected content, documents, or audio
- Use HTTPS for backend communication
- Enforce authorization server-side
- Do not rely on hidden UI for access control
- Do not include screenshots in diagnostics
- Sign production binaries and update packages
- Use a trusted update channel

# Coding Standards

- Enable nullable reference types where supported
- Use small, testable services
- Use constructor dependency injection where the existing architecture supports it
- Keep native Windows code isolated
- Avoid mutable global state
- Do not block the UI thread
- Dispose native and audio resources properly
- Support cancellation for long-running operations
- Use structured logging
- Add dependencies only when necessary
- Preserve existing naming and architecture
- Return complete, compilable code
- Do not modify unrelated files

# Change Process

Future agents must:

1. Inspect the existing implementation.
2. Identify the smallest required change.
3. List the files that will be modified.
4. Preserve existing public contracts unless change is necessary.
5. Update tests when behavior changes.
6. Update documentation when architecture or security decisions change.

# AI Response Format

Future implementation responses must use this format:

### Task

### Files affected

### Assumptions

### Implementation

### Build command

### Test steps

### Acceptance check

### Remaining risks
