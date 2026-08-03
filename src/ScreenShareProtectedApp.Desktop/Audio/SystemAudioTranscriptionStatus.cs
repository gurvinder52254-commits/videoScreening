using ScreenShareProtectedApp.Desktop.Audio.Capture;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;

namespace ScreenShareProtectedApp.Desktop.Audio;

public sealed record SystemAudioTranscriptionStatus(
    AudioCaptureState CaptureState,
    TranscriptionState TranscriptionState,
    string ProviderDisplayName,
    string? SessionId,
    string? DeviceId,
    string? DeviceName,
    DateTimeOffset? StartedAt,
    string CaptureStatusText,
    string ConnectionStatusText,
    string? ErrorMessage,
    bool AudioMayBeMissing,
    string? SourceFormatDescription,
    string? NormalizedFormatDescription)
{
    public bool IsListening =>
        CaptureState == AudioCaptureState.Capturing &&
        TranscriptionState == TranscriptionState.Listening;
}
