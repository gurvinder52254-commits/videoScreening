using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using ScreenShareProtectedApp.Desktop.Audio;
using ScreenShareProtectedApp.Desktop.Audio.Capture;
using ScreenShareProtectedApp.Desktop.Audio.Devices;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Tests;

/// <summary>
/// Recognizers close an utterance when they observe a pause, so the pipeline must forward a bounded run of
/// silent chunks. Dropping every silent chunk meant no final transcript segment was ever emitted until the
/// session was stopped.
/// </summary>
public sealed class SilenceForwardingTests
{
    [Fact]
    public async Task SilentChunksAfterSpeech_AreForwardedSoTheRecognizerCanCloseAnUtterance()
    {
        var capture = new ScriptedCaptureService();
        var provider = new CountingProvider();
        var normalizer = new ScriptedNormalizer();
        var service = CreateService(capture, provider, normalizer, maxTrailingSilenceChunks: 4);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", true), CancellationToken.None);

        normalizer.EnqueueAudible(2);
        normalizer.EnqueueSilent(2);
        capture.PushChunks(4);

        await WaitForAsync(() => provider.SendCallCount >= 4);

        Assert.Equal(4, provider.SendCallCount);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task SilenceBeyondTheConfiguredRun_IsDroppedSoAnIdleCallCostsNothing()
    {
        var capture = new ScriptedCaptureService();
        var provider = new CountingProvider();
        var normalizer = new ScriptedNormalizer();
        var service = CreateService(capture, provider, normalizer, maxTrailingSilenceChunks: 2);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", true), CancellationToken.None);

        normalizer.EnqueueAudible(1);
        normalizer.EnqueueSilent(10);
        capture.PushChunks(11);

        // 1 audible + 2 forwarded silent chunks; the remaining 8 silent chunks are dropped.
        await WaitForAsync(() => provider.SendCallCount >= 3);
        await Task.Delay(120);

        Assert.Equal(3, provider.SendCallCount);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task TheSilenceRunResets_WhenSpeechResumes()
    {
        var capture = new ScriptedCaptureService();
        var provider = new CountingProvider();
        var normalizer = new ScriptedNormalizer();
        var service = CreateService(capture, provider, normalizer, maxTrailingSilenceChunks: 1);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", true), CancellationToken.None);

        // speech, pause, speech, pause -> every chunk is forwarded because the run never exceeds 1.
        normalizer.EnqueueAudible(1);
        normalizer.EnqueueSilent(1);
        normalizer.EnqueueAudible(1);
        normalizer.EnqueueSilent(1);
        capture.PushChunks(4);

        await WaitForAsync(() => provider.SendCallCount >= 4);
        await Task.Delay(120);

        Assert.Equal(4, provider.SendCallCount);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task EmptyNormalizedChunks_AreStillSkipped()
    {
        var capture = new ScriptedCaptureService();
        var provider = new CountingProvider();
        var normalizer = new ScriptedNormalizer();
        var service = CreateService(capture, provider, normalizer, maxTrailingSilenceChunks: 4);

        await service.StartAsync(new AudioOutputDevice("default", "Speakers", true), CancellationToken.None);

        normalizer.EnqueueEmpty(3);
        capture.PushChunks(3);

        await Task.Delay(150);

        Assert.Equal(0, provider.SendCallCount);

        await service.StopAsync(CancellationToken.None);
    }

    private static SystemAudioTranscriptionService CreateService(
        ScriptedCaptureService capture,
        CountingProvider provider,
        ScriptedNormalizer normalizer,
        int maxTrailingSilenceChunks)
    {
        return new SystemAudioTranscriptionService(
            capture,
            normalizer,
            provider,
            Options.Create(new SystemAudioTranscriptionOptions
            {
                QueueCapacity = 64,
                CaptureChunkAggregationMilliseconds = 0,
                MaxTrailingSilenceChunks = maxTrailingSilenceChunks,
                StopDrainTimeoutMilliseconds = 250
            }),
            NullLogger<SystemAudioTranscriptionService>.Instance);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(15);
        }

        Assert.True(condition(), "Timed out waiting for the expected chunk count.");
    }

    private sealed class ScriptedNormalizer : IAudioFormatNormalizer
    {
        private readonly Queue<(bool Audible, bool Empty)> _script = new();

        public string TargetFormatDescription => "16 kHz, PCM 16-bit, mono";

        public void EnqueueAudible(int count)
        {
            for (var index = 0; index < count; index++)
            {
                _script.Enqueue((true, false));
            }
        }

        public void EnqueueSilent(int count)
        {
            for (var index = 0; index < count; index++)
            {
                _script.Enqueue((false, false));
            }
        }

        public void EnqueueEmpty(int count)
        {
            for (var index = 0; index < count; index++)
            {
                _script.Enqueue((false, true));
            }
        }

        public NormalizedAudioChunk Normalize(AudioChunk audioChunk)
        {
            var (audible, empty) = _script.Count > 0 ? _script.Dequeue() : (false, false);

            return new NormalizedAudioChunk(
                empty ? Array.Empty<byte>() : new byte[1600],
                16000,
                1,
                16,
                audioChunk.CapturedAt,
                TimeSpan.FromMilliseconds(50),
                ContainsAudibleSamples: audible);
        }
    }

#pragma warning disable CS0067
    private sealed class CountingProvider : IRealtimeTranscriptionService
    {
        private int _sendCallCount;

        public event Action<TranscriptionSegment>? PartialTranscriptReceived;

        public event Action<TranscriptionSegment>? FinalTranscriptReceived;

        public event Action<TranscriptionError>? TranscriptionFailed;

        public string ProviderDisplayName => "Counting provider";

        public int SendCallCount => Volatile.Read(ref _sendCallCount);

        public Task StartSessionAsync(TranscriptionOptions options, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task SendAudioAsync(ReadOnlyMemory<byte> audio, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _sendCallCount);
            return Task.CompletedTask;
        }

        public Task StopSessionAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
#pragma warning restore CS0067

    private sealed class ScriptedCaptureService : ISystemAudioCaptureService
    {
        public event Action<AudioChunk>? AudioChunkCaptured;

        public event Action<AudioCaptureState, string?>? CaptureStateChanged;

        public bool IsCapturing { get; private set; }

        public string? ActiveDeviceId { get; private set; }

        public string? ActiveDeviceName { get; private set; }

        public string? SourceFormatDescription => "48 kHz, 32-bit, 2 channel(s), IeeeFloat";

        public Task StartAsync(AudioOutputDevice device, CancellationToken cancellationToken)
        {
            ActiveDeviceId = device.DeviceId;
            ActiveDeviceName = device.FriendlyName;
            IsCapturing = true;
            CaptureStateChanged?.Invoke(AudioCaptureState.Capturing, null);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            IsCapturing = false;
            CaptureStateChanged?.Invoke(AudioCaptureState.Stopped, null);
            return Task.CompletedTask;
        }

        public void PushChunks(int count)
        {
            for (var index = 0; index < count; index++)
            {
                AudioChunkCaptured?.Invoke(new AudioChunk(
                    ActiveDeviceId ?? "default",
                    ActiveDeviceName ?? "Speakers",
                    new byte[3200],
                    3200,
                    WaveFormat.CreateIeeeFloatWaveFormat(48000, 2),
                    DateTimeOffset.UtcNow));
            }
        }
    }
}
