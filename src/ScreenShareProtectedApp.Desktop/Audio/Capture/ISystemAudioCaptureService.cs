using ScreenShareProtectedApp.Desktop.Audio.Devices;

namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public interface ISystemAudioCaptureService
{
    event Action<AudioChunk>? AudioChunkCaptured;

    event Action<AudioCaptureState, string?>? CaptureStateChanged;

    bool IsCapturing { get; }

    string? ActiveDeviceId { get; }

    string? ActiveDeviceName { get; }

    string? SourceFormatDescription { get; }

    Task StartAsync(AudioOutputDevice device, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
