namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public sealed record NormalizedAudioChunk(
    ReadOnlyMemory<byte> Audio,
    int SampleRateHz,
    short Channels,
    short BitsPerSample,
    DateTimeOffset CapturedAt,
    TimeSpan Duration,
    bool ContainsAudibleSamples);
