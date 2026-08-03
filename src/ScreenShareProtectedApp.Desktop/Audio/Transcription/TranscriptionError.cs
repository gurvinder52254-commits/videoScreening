namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public sealed record TranscriptionError(
    string Message,
    bool IsRecoverable,
    string? ProviderStatusCode);
