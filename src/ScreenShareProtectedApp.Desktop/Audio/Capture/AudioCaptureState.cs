namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public enum AudioCaptureState
{
    Idle,
    Initializing,
    Capturing,
    Stopping,
    Stopped,
    Error
}
