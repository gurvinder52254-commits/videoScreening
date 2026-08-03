using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using ScreenShareProtectedApp.Desktop.Audio.Devices;

namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public sealed class WasapiLoopbackCaptureService : ISystemAudioCaptureService, IDisposable
{
    private readonly ILogger<WasapiLoopbackCaptureService> _logger;

    private WasapiLoopbackCapture? _capture;
    private MMDevice? _device;
    private MMDeviceEnumerator? _deviceEnumerator;
    private TaskCompletionSource? _recordingStoppedCompletionSource;
    private bool _manualStopRequested;

    public WasapiLoopbackCaptureService(ILogger<WasapiLoopbackCaptureService> logger)
    {
        _logger = logger;
    }

    public event Action<AudioChunk>? AudioChunkCaptured;

    public event Action<AudioCaptureState, string?>? CaptureStateChanged;

    public bool IsCapturing { get; private set; }

    public string? ActiveDeviceId { get; private set; }

    public string? ActiveDeviceName { get; private set; }

    public string? SourceFormatDescription { get; private set; }

    public async Task StartAsync(AudioOutputDevice device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (IsCapturing)
        {
            await StopAsync(cancellationToken);
        }

        CaptureStateChanged?.Invoke(AudioCaptureState.Initializing, null);

        try
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _device = _deviceEnumerator.GetDevice(device.DeviceId);
            _capture = new WasapiLoopbackCapture(_device);
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            _recordingStoppedCompletionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _manualStopRequested = false;
            ActiveDeviceId = device.DeviceId;
            ActiveDeviceName = device.FriendlyName;
            SourceFormatDescription = DescribeWaveFormat(_capture.WaveFormat);

            _logger.LogInformation(
                "Starting WASAPI loopback capture. DeviceId={DeviceId}, DeviceName={DeviceName}, SourceFormat={SourceFormat}",
                ActiveDeviceId,
                ActiveDeviceName,
                SourceFormatDescription);

            _capture.StartRecording();
            IsCapturing = true;
            CaptureStateChanged?.Invoke(AudioCaptureState.Capturing, null);
        }
        catch (Exception exception)
        {
            CleanupCaptureResources();

            var message = "System audio capture could not start for the selected output device.";
            _logger.LogError(
                exception,
                "Failed to start WASAPI loopback capture. DeviceId={DeviceId}, DeviceName={DeviceName}",
                device.DeviceId,
                device.FriendlyName);

            CaptureStateChanged?.Invoke(AudioCaptureState.Error, message);
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_capture is null)
        {
            IsCapturing = false;
            CaptureStateChanged?.Invoke(AudioCaptureState.Stopped, null);
            return;
        }

        _manualStopRequested = true;
        CaptureStateChanged?.Invoke(AudioCaptureState.Stopping, null);

        _capture.StopRecording();
        if (_recordingStoppedCompletionSource is not null)
        {
            await _recordingStoppedCompletionSource.Task.WaitAsync(cancellationToken);
        }
    }

    public void Dispose()
    {
        CleanupCaptureResources();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || _capture is null || ActiveDeviceId is null || ActiveDeviceName is null)
        {
            return;
        }

        var buffer = GC.AllocateUninitializedArray<byte>(e.BytesRecorded);
        Buffer.BlockCopy(e.Buffer, 0, buffer, 0, e.BytesRecorded);

        AudioChunkCaptured?.Invoke(new AudioChunk(
            ActiveDeviceId,
            ActiveDeviceName,
            buffer,
            e.BytesRecorded,
            _capture.WaveFormat,
            DateTimeOffset.UtcNow));
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        IsCapturing = false;

        try
        {
            if (e.Exception is not null && !_manualStopRequested)
            {
                _logger.LogWarning(
                    e.Exception,
                    "WASAPI loopback capture stopped unexpectedly. DeviceId={DeviceId}, DeviceName={DeviceName}",
                    ActiveDeviceId ?? "Unknown",
                    ActiveDeviceName ?? "Unknown");

                CaptureStateChanged?.Invoke(
                    AudioCaptureState.Error,
                    "System audio capture stopped because the selected output device became unavailable.");
                return;
            }

            _logger.LogInformation(
                "WASAPI loopback capture stopped. DeviceId={DeviceId}, DeviceName={DeviceName}",
                ActiveDeviceId ?? "Unknown",
                ActiveDeviceName ?? "Unknown");

            CaptureStateChanged?.Invoke(AudioCaptureState.Stopped, null);
        }
        finally
        {
            _recordingStoppedCompletionSource?.TrySetResult();
            CleanupCaptureResources();
        }
    }

    private void CleanupCaptureResources()
    {
        if (_capture is not null)
        {
            _capture.DataAvailable -= OnDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            _capture.Dispose();
            _capture = null;
        }

        _device?.Dispose();
        _device = null;

        _deviceEnumerator?.Dispose();
        _deviceEnumerator = null;

        ActiveDeviceId = null;
        ActiveDeviceName = null;
        SourceFormatDescription = null;
        _recordingStoppedCompletionSource = null;
        _manualStopRequested = false;
    }

    private static string DescribeWaveFormat(WaveFormat waveFormat)
    {
        return $"{waveFormat.SampleRate} Hz, {waveFormat.BitsPerSample}-bit, {waveFormat.Channels} channel(s), {waveFormat.Encoding}";
    }
}
