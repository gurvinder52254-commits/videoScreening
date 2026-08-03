# ScreenShareProtectedApp

Proof-of-concept WPF desktop application that applies `SetWindowDisplayAffinity(..., WDA_EXCLUDEFROMCAPTURE)` to its own top-level windows and fails closed if the protection cannot be applied and verified.

Key references:

- [Architecture and delivery notes](docs/ArchitectureAndDelivery.md)
- [Manual test matrix](docs/ManualTestMatrix.md)

## Getting started

```powershell
dotnet build ScreenShareProtectedApp.sln -c Debug
dotnet run --project src\ScreenShareProtectedApp.Desktop -c Debug
```

### Groq API key

Speech-to-text and answer suggestions default to Groq. Supply the key through the environment, never
through a committed file:

```powershell
[Environment]::SetEnvironmentVariable('SCREENSHAREPROTECTEDAPP_Groq__ApiKey', '<your-key>', 'User')
```

Open a new terminal afterwards so the process inherits the variable. Without a key the application logs a
warning and falls back to the offline recognizer, and answer generation reports itself as unconfigured.

### Offline speech models (optional)

The offline recognizer is the fallback provider when no Groq key is present. Its models are large
third-party downloads and are not committed to this repository. To enable the fallback, download a model
from [alphacephei.com/vosk/models](https://alphacephei.com/vosk/models) and extract it so the layout
matches `SystemAudioTranscription:ModelPath` in `appsettings.json`:

```
assets/models/vosk-model-small-en-us-0.15/
  am/  conf/  graph/  ivector/
```

Set `SystemAudioTranscription:Provider` to `Vosk` to use it directly, or leave it as `GroqWhisper` and rely
on the automatic fallback.

Important limitation:

This application is designed around supported Windows capture-protection APIs. It does not claim protection against external cameras, HDMI capture hardware, malicious software, kernel or driver capture, or any capture mechanism that ignores Windows display-affinity protection.
