namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public enum TranscriptionState
{
    Idle,
    Connecting,
    Listening,
    Reconnecting,
    Stopping,
    Stopped,
    Error
}
