namespace ScreenShareProtectedApp.Desktop.Audio.Devices;

public interface IAudioDeviceService
{
    Task<IReadOnlyList<AudioOutputDevice>> GetOutputDevicesAsync(CancellationToken cancellationToken);

    Task<string?> GetDefaultOutputDeviceIdAsync(CancellationToken cancellationToken);
}
