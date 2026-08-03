using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using ScreenShareProtectedApp.Desktop.Audio;
using ScreenShareProtectedApp.Desktop.Audio.Capture;
using ScreenShareProtectedApp.Desktop.Audio.Devices;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Tests;

public sealed class SystemAudioTranscriptionServiceTests
{
    [Fact]
    public async Task QueueOverflow_SetsAudioMayBeMissingWarning()
    {
        var captureService = new FakeSystemAudioCaptureService();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstSendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new ScriptedRealtimeTranscriptionService
        {
            SendHandler = async (_, _) =>
            {
                firstSendStarted.TrySetResult();
                await gate.Task;
            }
        };

        var service = CreateService(
            captureService,
            provider,
            new FakeAudioFormatNormalizer(),
            queueCapacity: 1,
            captureChunkAggregationMilliseconds: 0);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", IsDefault: true), CancellationToken.None);

        captureService.PushChunk();
        await firstSendStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        captureService.PushChunk();
        captureService.PushChunk();

        await WaitForConditionAsync(() => service.CurrentStatus.AudioMayBeMissing, TimeSpan.FromSeconds(2));

        Assert.True(service.CurrentStatus.AudioMayBeMissing);
        Assert.Contains("queue", service.CurrentStatus.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        gate.TrySetResult();
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StopAsync_TransitionsToStopped()
    {
        var captureService = new FakeSystemAudioCaptureService();
        var provider = new ScriptedRealtimeTranscriptionService();
        var service = CreateService(
            captureService,
            provider,
            new FakeAudioFormatNormalizer(),
            queueCapacity: 4,
            captureChunkAggregationMilliseconds: 0);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", IsDefault: true), CancellationToken.None);
        captureService.PushChunk();
        await service.StopAsync(CancellationToken.None);

        Assert.False(service.IsRunning);
        Assert.Equal(AudioCaptureState.Stopped, service.CurrentStatus.CaptureState);
        Assert.Equal(TranscriptionState.Stopped, service.CurrentStatus.TranscriptionState);
    }

    [Fact]
    public async Task ProviderRetryLimit_TransitionsToError()
    {
        var captureService = new FakeSystemAudioCaptureService();
        var provider = new ScriptedRealtimeTranscriptionService
        {
            SendHandler = (_, _) => throw new InvalidOperationException("Provider failure")
        };

        var service = CreateService(
            captureService,
            provider,
            new FakeAudioFormatNormalizer(),
            queueCapacity: 4,
            captureChunkAggregationMilliseconds: 0,
            maxReconnectAttempts: 1,
            reconnectBaseDelayMilliseconds: 1,
            reconnectMaxDelayMilliseconds: 4);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", IsDefault: true), CancellationToken.None);
        captureService.PushChunk();

        await WaitForConditionAsync(
            () => service.CurrentStatus.TranscriptionState == TranscriptionState.Error,
            TimeSpan.FromSeconds(2));

        Assert.Equal(TranscriptionState.Error, service.CurrentStatus.TranscriptionState);
        Assert.False(service.IsRunning);
    }

    [Fact]
    public async Task AggregatedCaptureChunks_ReduceProviderSendOperations()
    {
        var captureService = new FakeSystemAudioCaptureService();
        var provider = new ScriptedRealtimeTranscriptionService();
        var normalizer = new FakeAudioFormatNormalizer();
        var service = CreateService(
            captureService,
            provider,
            normalizer,
            queueCapacity: 4,
            captureChunkAggregationMilliseconds: 100);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", IsDefault: true), CancellationToken.None);

        captureService.PushChunk(bytesRecorded: 8000);
        captureService.PushChunk(bytesRecorded: 8000);
        captureService.PushChunk(bytesRecorded: 8000);
        captureService.PushChunk(bytesRecorded: 8000);
        captureService.PushChunk(bytesRecorded: 8000);

        await WaitForConditionAsync(() => provider.SendCallCount >= 1, TimeSpan.FromSeconds(2));

        Assert.Equal(1, provider.SendCallCount);
        Assert.Equal(1, normalizer.NormalizeCallCount);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StopAsync_FlushesPendingAggregatedCaptureChunk()
    {
        var captureService = new FakeSystemAudioCaptureService();
        var provider = new ScriptedRealtimeTranscriptionService();
        var normalizer = new FakeAudioFormatNormalizer();
        var service = CreateService(
            captureService,
            provider,
            normalizer,
            queueCapacity: 4,
            captureChunkAggregationMilliseconds: 500);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", IsDefault: true), CancellationToken.None);

        captureService.PushChunk(bytesRecorded: 8000);
        captureService.PushChunk(bytesRecorded: 8000);

        Assert.Equal(0, provider.SendCallCount);

        await service.StopAsync(CancellationToken.None);

        Assert.Equal(1, provider.SendCallCount);
        Assert.Equal(1, normalizer.NormalizeCallCount);
    }

    private static SystemAudioTranscriptionService CreateService(
        FakeSystemAudioCaptureService captureService,
        ScriptedRealtimeTranscriptionService provider,
        IAudioFormatNormalizer normalizer,
        int queueCapacity,
        int captureChunkAggregationMilliseconds = 0,
        int maxReconnectAttempts = 3,
        int reconnectBaseDelayMilliseconds = 5,
        int reconnectMaxDelayMilliseconds = 25)
    {
        return new SystemAudioTranscriptionService(
            captureService,
            normalizer,
            provider,
            Options.Create(new SystemAudioTranscriptionOptions
            {
                QueueCapacity = queueCapacity,
                CaptureChunkAggregationMilliseconds = captureChunkAggregationMilliseconds,
                MaxReconnectAttempts = maxReconnectAttempts,
                ReconnectBaseDelayMilliseconds = reconnectBaseDelayMilliseconds,
                ReconnectMaxDelayMilliseconds = reconnectMaxDelayMilliseconds,
                StopDrainTimeoutMilliseconds = 100
            }),
            NullLogger<SystemAudioTranscriptionService>.Instance);
    }

    private static async Task WaitForConditionAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(condition(), "Timed out waiting for the expected condition.");
    }

    private sealed class FakeSystemAudioCaptureService : ISystemAudioCaptureService
    {
        public event Action<AudioChunk>? AudioChunkCaptured;

        public event Action<AudioCaptureState, string?>? CaptureStateChanged;

        public bool IsCapturing { get; private set; }

        public string? ActiveDeviceId { get; private set; }

        public string? ActiveDeviceName { get; private set; }

        public string? SourceFormatDescription { get; private set; } = "48 kHz, 32-bit, 2 channel(s), IeeeFloat";

        public Task StartAsync(AudioOutputDevice device, CancellationToken cancellationToken)
        {
            ActiveDeviceId = device.DeviceId;
            ActiveDeviceName = device.FriendlyName;
            IsCapturing = true;
            CaptureStateChanged?.Invoke(AudioCaptureState.Initializing, null);
            CaptureStateChanged?.Invoke(AudioCaptureState.Capturing, null);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            IsCapturing = false;
            CaptureStateChanged?.Invoke(AudioCaptureState.Stopping, null);
            CaptureStateChanged?.Invoke(AudioCaptureState.Stopped, null);
            return Task.CompletedTask;
        }

        public void PushChunk(int bytesRecorded = 3200)
        {
            AudioChunkCaptured?.Invoke(new AudioChunk(
                ActiveDeviceId ?? "default",
                ActiveDeviceName ?? "Speakers",
                new byte[bytesRecorded],
                bytesRecorded,
                WaveFormat.CreateIeeeFloatWaveFormat(48000, 2),
                DateTimeOffset.UtcNow));
        }
    }

    private sealed class FakeAudioFormatNormalizer : IAudioFormatNormalizer
    {
        public string TargetFormatDescription => "16 kHz, PCM 16-bit, mono";

        public int NormalizeCallCount { get; private set; }

        public NormalizedAudioChunk Normalize(AudioChunk audioChunk)
        {
            NormalizeCallCount++;
            return new NormalizedAudioChunk(
                new byte[1600],
                16000,
                1,
                16,
                audioChunk.CapturedAt,
                TimeSpan.FromMilliseconds(50),
                ContainsAudibleSamples: true);
        }
    }

#pragma warning disable CS0067
    private sealed class ScriptedRealtimeTranscriptionService : IRealtimeTranscriptionService
    {
        public event Action<TranscriptionSegment>? PartialTranscriptReceived;

        public event Action<TranscriptionSegment>? FinalTranscriptReceived;

        public event Action<TranscriptionError>? TranscriptionFailed;

        public string ProviderDisplayName => "Test provider";

        public Func<ReadOnlyMemory<byte>, CancellationToken, Task>? SendHandler { get; set; }

        public int SendCallCount { get; private set; }

        public Task StartSessionAsync(TranscriptionOptions options, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task SendAudioAsync(ReadOnlyMemory<byte> audio, CancellationToken cancellationToken)
        {
            SendCallCount++;
            if (SendHandler is not null)
            {
                return SendHandler(audio, cancellationToken);
            }

            return Task.CompletedTask;
        }

        public Task StopSessionAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
#pragma warning restore CS0067
}
