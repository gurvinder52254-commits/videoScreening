namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public sealed record TranscriptionSegment(
    string Text,
    bool IsFinal,
    DateTimeOffset StartedAt,
    DateTimeOffset ReceivedAt,
    double? Confidence);
