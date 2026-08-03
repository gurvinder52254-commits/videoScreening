using System.Threading.Channels;
using System.Globalization;
using System.Buffers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using ScreenShareProtectedApp.Desktop.Audio.Capture;
using ScreenShareProtectedApp.Desktop.Audio.Devices;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Desktop.Audio;

public sealed class SystemAudioTranscriptionService : ISystemAudioTranscriptionService, IAsyncDisposable
{
    private readonly ISystemAudioCaptureService _captureService;
    private readonly IAudioFormatNormalizer _audioFormatNormalizer;
    private readonly IRealtimeTranscriptionService _transcriptionService;
    private readonly ILogger<SystemAudioTranscriptionService> _logger;
    private readonly SystemAudioTranscriptionOptions _options;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly object _captureBatchLock = new();
    private readonly TimeSpan _captureChunkAggregationThreshold;

    private Channel<AudioChunk>? _audioQueue;
    private CancellationTokenSource? _sessionCancellationSource;
    private Task? _processingTask;
    private AudioOutputDevice? _activeDevice;
    private string? _sessionId;
    private bool _audioMayBeMissing;
    private int _retryAttemptCount;
    private int _queuedChunkCount;
    private int _consecutiveSilentChunkCount;
    private PendingAudioChunkBatch? _pendingCaptureBatch;

    public SystemAudioTranscriptionService(
        ISystemAudioCaptureService captureService,
        IAudioFormatNormalizer audioFormatNormalizer,
        IRealtimeTranscriptionService transcriptionService,
        IOptions<SystemAudioTranscriptionOptions> options,
        ILogger<SystemAudioTranscriptionService> logger)
    {
        _captureService = captureService;
        _audioFormatNormalizer = audioFormatNormalizer;
        _transcriptionService = transcriptionService;
        _logger = logger;
        _options = options.Value;
        _captureChunkAggregationThreshold = TimeSpan.FromMilliseconds(Math.Max(0, _options.CaptureChunkAggregationMilliseconds));

        CurrentStatus = CreateIdleStatus();

        _captureService.AudioChunkCaptured += OnAudioChunkCaptured;
        _captureService.CaptureStateChanged += OnCaptureStateChanged;
        _transcriptionService.PartialTranscriptReceived += segment => PartialTranscriptReceived?.Invoke(segment);
        _transcriptionService.FinalTranscriptReceived += segment => FinalTranscriptReceived?.Invoke(segment);
        _transcriptionService.TranscriptionFailed += OnTranscriptionFailed;
    }

    public event Action<SystemAudioTranscriptionStatus>? StatusChanged;

    public event Action<TranscriptionSegment>? PartialTranscriptReceived;

    public event Action<TranscriptionSegment>? FinalTranscriptReceived;

    public bool IsRunning { get; private set; }

    public SystemAudioTranscriptionStatus CurrentStatus { get; private set; }

    public async Task StartAsync(AudioOutputDevice device, CancellationToken cancellationToken)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);

        try
        {
            if (IsRunning)
            {
                return;
            }

            _activeDevice = device;
            _sessionId = Guid.NewGuid().ToString("D");
            _audioMayBeMissing = false;
            _retryAttemptCount = 0;
            _queuedChunkCount = 0;
            _consecutiveSilentChunkCount = 0;
            ResetPendingCaptureBatch();
            IsRunning = true;

            _audioQueue = Channel.CreateBounded<AudioChunk>(new BoundedChannelOptions(Math.Max(4, _options.QueueCapacity))
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });

            _sessionCancellationSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var startedAt = DateTimeOffset.UtcNow;

            PublishStatus(CurrentStatus with
            {
                CaptureState = AudioCaptureState.Initializing,
                TranscriptionState = TranscriptionState.Connecting,
                SessionId = _sessionId,
                DeviceId = device.DeviceId,
                DeviceName = device.FriendlyName,
                StartedAt = startedAt,
                CaptureStatusText = "Initializing audio",
                ConnectionStatusText = "Connecting to transcription service",
                ErrorMessage = null,
                AudioMayBeMissing = false,
                NormalizedFormatDescription = _audioFormatNormalizer.TargetFormatDescription
            });

            await _transcriptionService.StartSessionAsync(BuildTranscriptionOptions(device), cancellationToken);
            _processingTask = ProcessAudioQueueAsync(_sessionCancellationSource.Token);
            await _captureService.StartAsync(device, cancellationToken);

            _logger.LogInformation(
                "Started system-audio transcription. SessionId={SessionId}, DeviceId={DeviceId}, DeviceName={DeviceName}, NormalizedFormat={NormalizedFormat}",
                _sessionId,
                device.DeviceId,
                device.FriendlyName,
                _audioFormatNormalizer.TargetFormatDescription);

            PublishStatus(CurrentStatus with
            {
                CaptureState = AudioCaptureState.Capturing,
                TranscriptionState = TranscriptionState.Listening,
                SessionId = _sessionId,
                DeviceId = device.DeviceId,
                DeviceName = device.FriendlyName,
                StartedAt = startedAt,
                CaptureStatusText = "Listening to system audio",
                ConnectionStatusText = $"{_transcriptionService.ProviderDisplayName} connected",
                ErrorMessage = null,
                AudioMayBeMissing = false,
                SourceFormatDescription = _captureService.SourceFormatDescription,
                NormalizedFormatDescription = _audioFormatNormalizer.TargetFormatDescription
            });
        }
        catch (Exception exception)
        {
            var startFailureMessage = exception is InvalidOperationException or NotSupportedException
                ? exception.Message
                : "System-audio transcription could not start.";

            _logger.LogError(
                exception,
                "Failed to start system-audio transcription. DeviceId={DeviceId}, DeviceName={DeviceName}",
                device.DeviceId,
                device.FriendlyName);

            await StopCoreAsync(CancellationToken.None, startFailureMessage, isError: true);
            throw;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);

        try
        {
            await StopCoreAsync(cancellationToken, terminalErrorMessage: null, isError: false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        _lifecycleLock.Dispose();
    }

    private async Task StopCoreAsync(
        CancellationToken cancellationToken,
        string? terminalErrorMessage,
        bool isError)
    {
        if (!IsRunning && _processingTask is null && !_captureService.IsCapturing)
        {
            PublishStatus(CreateTerminalStatus(terminalErrorMessage, isError));
            return;
        }

        var sessionId = _sessionId;
        PublishStatus(CurrentStatus with
        {
            CaptureState = AudioCaptureState.Stopping,
            TranscriptionState = TranscriptionState.Stopping,
            CaptureStatusText = "Stopping",
            ConnectionStatusText = "Stopping transcription service",
            ErrorMessage = terminalErrorMessage ?? CurrentStatus.ErrorMessage
        });

        IsRunning = false;

        try
        {
            await _captureService.StopAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Stopping WASAPI loopback capture raised an exception.");
        }

        var pendingCaptureChunk = DrainPendingCaptureBatch();
        if (pendingCaptureChunk is not null)
        {
            EnqueueAudioChunk(pendingCaptureChunk);
        }

        _audioQueue?.Writer.TryComplete();

        if (_processingTask is not null)
        {
            using var drainTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            drainTimeout.CancelAfter(Math.Max(250, _options.StopDrainTimeoutMilliseconds));
            try
            {
                await _processingTask.WaitAsync(drainTimeout.Token);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning(
                    "Timed out while draining the transcription queue. SessionId={SessionId}",
                    sessionId ?? "Unknown");
            }
        }

        if (_sessionCancellationSource is not null)
        {
            _sessionCancellationSource.Cancel();
        }

        try
        {
            await _transcriptionService.StopSessionAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Stopping the transcription provider raised an exception. SessionId={SessionId}",
                sessionId ?? "Unknown");
        }

        _sessionCancellationSource?.Dispose();
        _sessionCancellationSource = null;
        _processingTask = null;
        _audioQueue = null;
        _activeDevice = null;
        _sessionId = null;
        _retryAttemptCount = 0;
        _queuedChunkCount = 0;
        _consecutiveSilentChunkCount = 0;

        PublishStatus(CreateTerminalStatus(terminalErrorMessage, isError));
    }

    private async Task ProcessAudioQueueAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_audioQueue is null)
            {
                return;
            }

            var maxTrailingSilenceChunks = Math.Max(0, _options.MaxTrailingSilenceChunks);

            while (await _audioQueue.Reader.WaitToReadAsync(cancellationToken))
            {
                while (_audioQueue.Reader.TryRead(out var audioChunk))
                {
                    Interlocked.Decrement(ref _queuedChunkCount);
                    var normalizedChunk = _audioFormatNormalizer.Normalize(audioChunk);
                    if (normalizedChunk.Audio.IsEmpty)
                    {
                        continue;
                    }

                    // A recognizer needs to observe the pause that ends an utterance, so a bounded run of
                    // silent chunks is forwarded after speech. Beyond that run, silence is dropped so an idle
                    // call costs nothing.
                    if (!normalizedChunk.ContainsAudibleSamples)
                    {
                        if (_consecutiveSilentChunkCount >= maxTrailingSilenceChunks)
                        {
                            continue;
                        }

                        _consecutiveSilentChunkCount++;
                    }
                    else
                    {
                        _consecutiveSilentChunkCount = 0;
                    }

                    await SendWithRetryAsync(normalizedChunk, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown path.
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "The system-audio transcription pipeline failed. SessionId={SessionId}",
                _sessionId ?? "Unknown");

            _ = StopDueToErrorAsync("System-audio transcription stopped because the audio pipeline failed.");
        }
    }

    private async Task SendWithRetryAsync(NormalizedAudioChunk normalizedChunk, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await _transcriptionService.SendAudioAsync(normalizedChunk.Audio, cancellationToken);
                _retryAttemptCount = 0;
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                var recovered = await TryRecoverFromTranscriptionFailureAsync(exception, cancellationToken);
                if (!recovered)
                {
                    throw;
                }
            }
        }
    }

    private async Task<bool> TryRecoverFromTranscriptionFailureAsync(
        Exception exception,
        CancellationToken cancellationToken)
    {
        _retryAttemptCount++;
        _audioMayBeMissing = true;

        if (_retryAttemptCount > Math.Max(0, _options.MaxReconnectAttempts))
        {
            _logger.LogError(
                exception,
                "Transcription reconnect limit reached. SessionId={SessionId}, RetryAttemptCount={RetryAttemptCount}",
                _sessionId ?? "Unknown",
                _retryAttemptCount);

            await StopDueToErrorAsync(
                "The transcription connection could not recover. Some audio may not have been transcribed.");
            return false;
        }

        var delayMilliseconds = Math.Min(
            Math.Max(250, _options.ReconnectMaxDelayMilliseconds),
            Math.Max(100, _options.ReconnectBaseDelayMilliseconds) * (int)Math.Pow(2, _retryAttemptCount - 1));

        _logger.LogWarning(
            exception,
            "Transcription send failed. Reconnecting. SessionId={SessionId}, RetryAttempt={RetryAttempt}, DelayMs={DelayMs}",
            _sessionId ?? "Unknown",
            _retryAttemptCount,
            delayMilliseconds);

        PublishStatus(CurrentStatus with
        {
            TranscriptionState = TranscriptionState.Reconnecting,
            ConnectionStatusText = $"Reconnecting to {_transcriptionService.ProviderDisplayName} ({_retryAttemptCount}/{Math.Max(1, _options.MaxReconnectAttempts)})",
            ErrorMessage = "Some audio may not have been transcribed while the connection recovers.",
            AudioMayBeMissing = true
        });

        try
        {
            await _transcriptionService.StopSessionAsync(CancellationToken.None);
        }
        catch (Exception stopException)
        {
            _logger.LogDebug(stopException, "Stopping the failed transcription session raised an exception.");
        }

        await Task.Delay(delayMilliseconds, cancellationToken);

        if (_activeDevice is null)
        {
            return false;
        }

        await _transcriptionService.StartSessionAsync(BuildTranscriptionOptions(_activeDevice), cancellationToken);

        PublishStatus(CurrentStatus with
        {
            TranscriptionState = TranscriptionState.Listening,
            ConnectionStatusText = $"{_transcriptionService.ProviderDisplayName} connected",
            ErrorMessage = "Some audio may not have been transcribed while the connection recovered.",
            AudioMayBeMissing = true
        });

        return true;
    }

    private void OnAudioChunkCaptured(AudioChunk audioChunk)
    {
        if (_audioQueue is null)
        {
            return;
        }

        var chunkToEnqueue = AggregateAudioChunk(audioChunk);
        if (chunkToEnqueue is not null)
        {
            EnqueueAudioChunk(chunkToEnqueue);
        }
    }

    private void EnqueueAudioChunk(AudioChunk audioChunk)
    {
        if (_audioQueue is null)
        {
            return;
        }

        var queueCapacity = Math.Max(1, _options.QueueCapacity);
        if (Volatile.Read(ref _queuedChunkCount) >= queueCapacity && _audioQueue.Reader.TryRead(out _))
        {
            Interlocked.Decrement(ref _queuedChunkCount);
            MarkAudioDroppedBecauseQueueOverflowed();
        }

        if (_audioQueue.Writer.TryWrite(audioChunk))
        {
            Interlocked.Increment(ref _queuedChunkCount);
            return;
        }

        MarkAudioDroppedBecauseQueueOverflowed();
    }

    private void OnCaptureStateChanged(AudioCaptureState captureState, string? message)
    {
        switch (captureState)
        {
            case AudioCaptureState.Initializing:
                PublishStatus(CurrentStatus with
                {
                    CaptureState = captureState,
                    CaptureStatusText = "Initializing audio"
                });
                break;
            case AudioCaptureState.Capturing:
                PublishStatus(CurrentStatus with
                {
                    CaptureState = captureState,
                    CaptureStatusText = "Listening to system audio",
                    SourceFormatDescription = _captureService.SourceFormatDescription
                });
                break;
            case AudioCaptureState.Stopping:
                PublishStatus(CurrentStatus with
                {
                    CaptureState = captureState,
                    CaptureStatusText = "Stopping"
                });
                break;
            case AudioCaptureState.Stopped:
                PublishStatus(CurrentStatus with
                {
                    CaptureState = captureState,
                    CaptureStatusText = "Stopped"
                });
                break;
            case AudioCaptureState.Error:
                _ = StopDueToErrorAsync(message ?? "System-audio capture stopped unexpectedly.");
                break;
        }
    }

    private void OnTranscriptionFailed(TranscriptionError error)
    {
        if (!IsRunning)
        {
            return;
        }

        _logger.LogWarning(
            "The transcription provider reported a failure. Recoverable={IsRecoverable}, ProviderStatusCode={ProviderStatusCode}, Message={Message}",
            error.IsRecoverable,
            error.ProviderStatusCode ?? "None",
            error.Message);

        if (!error.IsRecoverable)
        {
            _ = StopDueToErrorAsync(error.Message);
        }
    }

    private Task StopDueToErrorAsync(string message)
    {
        return StopDueToErrorLockedAsync(message);
    }

    private async Task StopDueToErrorLockedAsync(string message)
    {
        await _lifecycleLock.WaitAsync(CancellationToken.None);

        try
        {
            await StopCoreAsync(CancellationToken.None, message, isError: true);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private TranscriptionOptions BuildTranscriptionOptions(AudioOutputDevice device)
    {
        var preferredLanguage = string.IsNullOrWhiteSpace(_options.Language)
            ? CultureInfo.CurrentUICulture.Name
            : _options.Language;

        return new TranscriptionOptions(
            _sessionId ?? Guid.NewGuid().ToString("D"),
            _options.TargetSampleRateHz,
            _options.TargetChannels,
            _options.TargetBitsPerSample,
            device.DeviceId,
            device.FriendlyName,
            preferredLanguage);
    }

    private void PublishStatus(SystemAudioTranscriptionStatus status)
    {
        CurrentStatus = status;
        StatusChanged?.Invoke(status);
    }

    private void MarkAudioDroppedBecauseQueueOverflowed()
    {
        _audioMayBeMissing = true;
        _logger.LogWarning(
            "The transcription queue overflowed; the oldest queued audio chunk was dropped. SessionId={SessionId}",
            _sessionId ?? "Unknown");

        PublishStatus(CurrentStatus with
        {
            AudioMayBeMissing = true,
            ErrorMessage = "Some audio may not have been transcribed because the transcription queue was full."
        });
    }

    private AudioChunk? AggregateAudioChunk(AudioChunk audioChunk)
    {
        lock (_captureBatchLock)
        {
            if (_captureChunkAggregationThreshold <= TimeSpan.Zero)
            {
                return audioChunk;
            }

            if (_pendingCaptureBatch is null)
            {
                _pendingCaptureBatch = new PendingAudioChunkBatch(audioChunk);
            }
            else if (_pendingCaptureBatch.CanAppend(audioChunk))
            {
                _pendingCaptureBatch.Append(audioChunk);
            }
            else
            {
                var flushedChunk = _pendingCaptureBatch.ToAudioChunk();
                _pendingCaptureBatch = new PendingAudioChunkBatch(audioChunk);
                if (_pendingCaptureBatch.Duration >= _captureChunkAggregationThreshold)
                {
                    var currentChunk = _pendingCaptureBatch.ToAudioChunk();
                    _pendingCaptureBatch = null;
                    return currentChunk;
                }

                return flushedChunk;
            }

            if (_pendingCaptureBatch.Duration >= _captureChunkAggregationThreshold)
            {
                var aggregatedChunk = _pendingCaptureBatch.ToAudioChunk();
                _pendingCaptureBatch = null;
                return aggregatedChunk;
            }

            return null;
        }
    }

    private AudioChunk? DrainPendingCaptureBatch()
    {
        lock (_captureBatchLock)
        {
            if (_pendingCaptureBatch is null)
            {
                return null;
            }

            var aggregatedChunk = _pendingCaptureBatch.ToAudioChunk();
            _pendingCaptureBatch = null;
            return aggregatedChunk;
        }
    }

    private void ResetPendingCaptureBatch()
    {
        lock (_captureBatchLock)
        {
            _pendingCaptureBatch = null;
        }
    }

    private SystemAudioTranscriptionStatus CreateIdleStatus()
    {
        return new SystemAudioTranscriptionStatus(
            AudioCaptureState.Idle,
            TranscriptionState.Idle,
            _transcriptionService.ProviderDisplayName,
            SessionId: null,
            DeviceId: null,
            DeviceName: null,
            StartedAt: null,
            CaptureStatusText: "Idle",
            ConnectionStatusText: $"{_transcriptionService.ProviderDisplayName} is idle",
            ErrorMessage: null,
            AudioMayBeMissing: false,
            SourceFormatDescription: null,
            NormalizedFormatDescription: _audioFormatNormalizer.TargetFormatDescription);
    }

    private SystemAudioTranscriptionStatus CreateTerminalStatus(string? terminalErrorMessage, bool isError)
    {
        return CreateIdleStatus() with
        {
            CaptureState = isError ? AudioCaptureState.Error : AudioCaptureState.Stopped,
            TranscriptionState = isError ? TranscriptionState.Error : TranscriptionState.Stopped,
            CaptureStatusText = isError ? "Error" : "Stopped",
            ConnectionStatusText = isError
                ? $"{_transcriptionService.ProviderDisplayName} disconnected"
                : "Stopped",
            ErrorMessage = terminalErrorMessage,
            AudioMayBeMissing = _audioMayBeMissing
        };
    }

    private sealed class PendingAudioChunkBatch
    {
        private readonly ArrayBufferWriter<byte> _writer;

        public PendingAudioChunkBatch(AudioChunk audioChunk)
        {
            DeviceId = audioChunk.DeviceId;
            DeviceName = audioChunk.DeviceName;
            WaveFormat = audioChunk.WaveFormat;
            CapturedAt = audioChunk.CapturedAt;
            Duration = GetDuration(audioChunk);
            _writer = new ArrayBufferWriter<byte>(Math.Max(audioChunk.BytesRecorded, 4096));
            _writer.Write(audioChunk.Buffer.AsSpan(0, audioChunk.BytesRecorded));
        }

        public string DeviceId { get; }

        public string DeviceName { get; }

        public WaveFormat WaveFormat { get; }

        public DateTimeOffset CapturedAt { get; }

        public TimeSpan Duration { get; private set; }

        public bool CanAppend(AudioChunk audioChunk)
        {
            return string.Equals(DeviceId, audioChunk.DeviceId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(DeviceName, audioChunk.DeviceName, StringComparison.Ordinal) &&
                HaveEquivalentWaveFormat(WaveFormat, audioChunk.WaveFormat);
        }

        public void Append(AudioChunk audioChunk)
        {
            _writer.Write(audioChunk.Buffer.AsSpan(0, audioChunk.BytesRecorded));
            Duration += GetDuration(audioChunk);
        }

        public AudioChunk ToAudioChunk()
        {
            var buffer = _writer.WrittenMemory.ToArray();
            return new AudioChunk(
                DeviceId,
                DeviceName,
                buffer,
                buffer.Length,
                WaveFormat,
                CapturedAt);
        }

        private static bool HaveEquivalentWaveFormat(WaveFormat left, WaveFormat right)
        {
            return left.Encoding == right.Encoding &&
                left.SampleRate == right.SampleRate &&
                left.BitsPerSample == right.BitsPerSample &&
                left.Channels == right.Channels &&
                left.BlockAlign == right.BlockAlign &&
                left.AverageBytesPerSecond == right.AverageBytesPerSecond;
        }

        private static TimeSpan GetDuration(AudioChunk audioChunk)
        {
            return audioChunk.WaveFormat.AverageBytesPerSecond <= 0
                ? TimeSpan.Zero
                : TimeSpan.FromSeconds(audioChunk.BytesRecorded / (double)audioChunk.WaveFormat.AverageBytesPerSecond);
        }
    }
}
