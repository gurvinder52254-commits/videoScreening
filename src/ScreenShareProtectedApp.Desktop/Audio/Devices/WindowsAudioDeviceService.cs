using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;

namespace ScreenShareProtectedApp.Desktop.Audio.Devices;

public sealed class WindowsAudioDeviceService : IAudioDeviceService
{
    private readonly ILogger<WindowsAudioDeviceService> _logger;

    public WindowsAudioDeviceService(ILogger<WindowsAudioDeviceService> logger)
    {
        _logger = logger;
    }

    public Task<IReadOnlyList<AudioOutputDevice>> GetOutputDevicesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var enumerator = new MMDeviceEnumerator();
        string? defaultDeviceId = TryGetDefaultOutputDeviceId(enumerator);

        var devices = enumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .Select(static device => new
            {
                device.ID,
                device.FriendlyName
            })
            .Select(device => new AudioOutputDevice(
                device.ID,
                string.IsNullOrWhiteSpace(device.FriendlyName) ? "Unnamed output device" : device.FriendlyName,
                string.Equals(device.ID, defaultDeviceId, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(device => device.IsDefault)
            .ThenBy(device => device.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        _logger.LogInformation(
            "Enumerated {DeviceCount} active render devices. DefaultDeviceId={DefaultDeviceId}",
            devices.Length,
            defaultDeviceId ?? "None");

        return Task.FromResult<IReadOnlyList<AudioOutputDevice>>(devices);
    }

    public Task<string?> GetDefaultOutputDeviceIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var enumerator = new MMDeviceEnumerator();
        return Task.FromResult(TryGetDefaultOutputDeviceId(enumerator));
    }

    private string? TryGetDefaultOutputDeviceId(MMDeviceEnumerator enumerator)
    {
        try
        {
            using var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return defaultDevice.ID;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "No default audio render endpoint was available while enumerating output devices.");
            return null;
        }
    }
}
