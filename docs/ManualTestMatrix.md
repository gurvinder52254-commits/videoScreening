# Manual test record template

Record these fields for every execution:

- Test ID
- Date
- Tester
- Application version
- Windows version
- Capture application
- Capture application version
- Capture mode
- Monitor configuration
- GPU information
- Expected result
- Actual result
- Pass or fail
- Screenshot or video evidence
- Notes

Use only sample data in evidence.

# Windows tools

| Test ID | Tool | Capture mode | Expected result |
| --- | --- | --- | --- |
| WIN-001 | Snipping Tool | Rectangular snip over protected window | Protected window omitted or blanked if the tool respects the API |
| WIN-002 | Snipping Tool | Window snip on protected window | Protected window omitted or blanked |
| WIN-003 | Snipping Tool | Full-screen snip | Protected window omitted or blanked |
| WIN-004 | Print Screen | Full-screen capture | Protected window omitted or blanked |
| WIN-005 | Alt + Print Screen | Active-window capture | Protected window omitted or blanked |
| WIN-006 | Win + Shift + S | Rectangular capture | Protected window omitted or blanked |
| WIN-007 | Xbox Game Bar | Screen recording | Protected window omitted or blanked |
| WIN-008 | Main vs unprotected comparison | Protected and unprotected windows side by side | Protected window hidden or blank, unprotected window visible |

# Zoom

| Test ID | Setup | Capture mode | Expected result |
| --- | --- | --- | --- |
| ZOOM-001 | Zoom started before app | Entire screen share | Protected windows omitted or blank if Zoom respects the Windows API and selected capture backend |
| ZOOM-002 | App started before Zoom | Entire screen share | Same as above |
| ZOOM-003 | Single monitor | Application window share | Protected main window omitted or blank if app-window sharing honors the API |
| ZOOM-004 | Multi-monitor | Share monitor 1 with protected window on monitor 1 | Protected window omitted or blank |
| ZOOM-005 | Multi-monitor | Move protected window from monitor 1 to monitor 2 during share | Protection result remains stable after move |
| ZOOM-006 | Restore flow | Minimize and restore protected window during live share | No transient exposure of sensitive content |
| ZOOM-007 | Secondary protected window | Share screen containing both protected windows | Both protected windows omitted or blank |
| ZOOM-008 | Backend variation | Toggle any available Zoom capture setting | Record backend-specific differences without claiming universal behavior |

Validation note:

Use a second participant device to confirm what remote viewers receive.

# Microsoft Teams

| Test ID | Setup | Capture mode | Expected result |
| --- | --- | --- | --- |
| TEAMS-001 | Latest desktop client | Entire screen share | Protected windows omitted or blank if Teams respects the Windows API and current backend |
| TEAMS-002 | Latest desktop client | Application window share | Protected window omitted or blank |
| TEAMS-003 | Single monitor | Entire screen share | Protected window omitted or blank |
| TEAMS-004 | Multi-monitor | Share a monitor containing the protected window | Protected window omitted or blank |
| TEAMS-005 | Secondary protected window | Share screen containing both protected windows | Both protected windows omitted or blank |
| TEAMS-006 | Restore flow | Minimize and restore protected window | No transient exposure of protected content |

Validation note:

Confirm the remote result from a second Teams participant device.

# Google Meet

| Test ID | Browser | Capture mode | Expected result |
| --- | --- | --- | --- |
| MEET-001 | Microsoft Edge | Entire screen sharing | Protected windows omitted or blank if browser capture path respects the Windows API |
| MEET-002 | Microsoft Edge | Window sharing | Protected main window omitted or blank |
| MEET-003 | Google Chrome | Entire screen sharing | Protected windows omitted or blank |
| MEET-004 | Google Chrome | Window sharing | Protected main window omitted or blank |
| MEET-005 | Edge or Chrome | Browser tab sharing | Not applicable to the WPF window itself; confirm that only the browser tab is shared |

# OBS Studio

| Test ID | Capture backend | Renderer or config | Expected result |
| --- | --- | --- | --- |
| OBS-001 | Display Capture | Default renderer | Result depends on backend support; document exact behavior |
| OBS-002 | Window Capture | Default renderer | Result depends on backend support; document exact behavior |
| OBS-003 | Windows Graphics Capture | Default renderer | Result depends on backend support; document exact behavior |
| OBS-004 | Legacy capture path | Default renderer | Result depends on backend support; document exact behavior |
| OBS-005 | Hardware acceleration on | Current GPU stack | Record whether protection remains effective |
| OBS-006 | Hardware acceleration off | Current GPU stack | Record any differences |

OBS note:

Do not claim identical behavior across all OBS backends. Treat each backend as a separate validation item.

# System-audio transcription

| Test ID | Scenario | Expected result |
| --- | --- | --- |
| AUD-001 | Select the active speakers or headphones, start transcription, and play a clearly spoken YouTube video | Partial transcript text appears quickly and final transcript entries are appended without duplicates |
| AUD-002 | Start transcription and play a song with vocals | Vocal lyrics may be detected as speech, but lyric accuracy is not guaranteed |
| AUD-003 | Start transcription, keep headphones selected, and receive speech from Zoom, Teams, Meet, or another calling app | The caller audio is eligible for transcription because it is routed through the selected output device |
| AUD-004 | Start transcription and switch the Windows output device or disconnect Bluetooth headphones | The session stops safely or surfaces a clear device-unavailable error without crashing |
| AUD-005 | Start transcription with no audio playing for two minutes | The app remains stable, keeps listening, and does not append empty transcript entries |
| AUD-006 | Start transcription and confirm the provider, device name, listening indicator, and elapsed time remain visible until Stop is pressed | Capture does not run silently and the stop control remains available throughout the session |

# Multi-monitor and lifecycle

| Test ID | Scenario | Expected result |
| --- | --- | --- |
| MM-001 | Launch on monitor 1 | Protection verifies before sensitive content appears |
| MM-002 | Launch on monitor 2 | Same as above |
| MM-003 | Drag protected window between monitors | No transient exposure and no loss of protection status |
| MM-004 | Open protected secondary window on different monitor | Secondary window independently verifies and remains protected |
| MM-005 | Compare with unprotected test window | Unprotected window remains visible to capture tools that blank the protected windows |

# Remote and virtual environments

| Test ID | Environment | Expected result |
| --- | --- | --- |
| REM-001 | RDP client capturing host screen | Environment-specific; do not guarantee protection |
| REM-002 | Inside active RDP session | Environment-specific; do not guarantee protection |
| REM-003 | Hyper-V guest capture | Environment-specific; do not guarantee protection |
| REM-004 | VMware guest capture | Environment-specific; do not guarantee protection |
| REM-005 | Citrix session | Environment-specific; do not guarantee protection |
| REM-006 | Azure Virtual Desktop | Environment-specific; do not guarantee protection |
| REM-007 | Windows 365 | Environment-specific; do not guarantee protection |

# Acceptance criteria mapping

Use the following closure checks:

- `AC-001`: Application compiles and runs.
- `AC-002`: `WDA_EXCLUDEFROMCAPTURE` is applied successfully to the main window.
- `AC-003`: `GetWindowDisplayAffinity` verifies the applied affinity.
- `AC-004`: Sensitive content is hidden until protection is verified.
- `AC-005`: Simulated or actual protection failure produces a fail-closed screen.
- `AC-006`: Protected secondary window is independently protected.
- `AC-007`: Zoom testing is validated from a second participant device.
- `AC-008`: Teams testing is validated from a second participant device.
- `AC-009`: Google Meet testing is completed in both Edge and Chrome.
- `AC-010`: OBS validation is recorded across multiple capture backends.
- `AC-011`: Results clearly distinguish confirmed behavior, expected behavior, and unsupported scenarios.
- `AC-012`: System-audio transcription captures spoken output from the selected Windows render device.
- `AC-013`: Partial transcript replacement and final transcript appending behave correctly during live transcription.
- `AC-014`: Audio sessions stop safely on device loss, explicit stop, and no-audio conditions.
