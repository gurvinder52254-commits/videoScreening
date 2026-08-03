using NAudio.Wave;

namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public sealed record AudioChunk(
    string DeviceId,
    string DeviceName,
    byte[] Buffer,
    int BytesRecorded,
    WaveFormat WaveFormat,
    DateTimeOffset CapturedAt);
