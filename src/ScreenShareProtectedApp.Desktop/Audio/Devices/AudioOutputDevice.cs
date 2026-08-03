namespace ScreenShareProtectedApp.Desktop.Audio.Devices;

public sealed record AudioOutputDevice(
    string DeviceId,
    string FriendlyName,
    bool IsDefault)
{
    public string DisplayName => IsDefault ? $"{FriendlyName} (Default)" : FriendlyName;
}
