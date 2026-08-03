namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public sealed record TranscriptionOptions(
    string SessionId,
    int SampleRateHz,
    short Channels,
    short BitsPerSample,
    string SelectedDeviceId,
    string SelectedDeviceName,
    string Language);
