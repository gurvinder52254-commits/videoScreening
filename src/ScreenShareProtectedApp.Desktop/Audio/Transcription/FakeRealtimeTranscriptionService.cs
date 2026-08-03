using Microsoft.Extensions.Logging;

namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public sealed class FakeRealtimeTranscriptionService : IRealtimeTranscriptionService
{
    private readonly ILogger<FakeRealtimeTranscriptionService> _logger;

    private TranscriptionOptions? _options;
    private DateTimeOffset _sessionStartedAt;
    private DateTimeOffset _currentWindowStartedAt;
    private TimeSpan _totalAudioDuration;
    private TimeSpan _audioSinceLastPartial;
    private TimeSpan _audioSinceLastFinal;
    private string _lastPartialText = string.Empty;
    private bool _sessionActive;

    public FakeRealtimeTranscriptionService(ILogger<FakeRealtimeTranscriptionService> logger)
    {
        _logger = logger;
    }

    public event Action<TranscriptionSegment>? PartialTranscriptReceived;

    public event Action<TranscriptionSegment>? FinalTranscriptReceived;

    public event Action<TranscriptionError>? TranscriptionFailed;

    public string ProviderDisplayName => "Development transcription stub";

    public Task StartSessionAsync(TranscriptionOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _options = options;
        _sessionStartedAt = DateTimeOffset.UtcNow;
        _currentWindowStartedAt = _sessionStartedAt;
        _totalAudioDuration = TimeSpan.Zero;
        _audioSinceLastPartial = TimeSpan.Zero;
        _audioSinceLastFinal = TimeSpan.Zero;
        _lastPartialText = string.Empty;
        _sessionActive = true;

        _logger.LogInformation(
            "Started development transcription session. SessionId={SessionId}, DeviceId={DeviceId}, DeviceName={DeviceName}, Language={Language}",
            options.SessionId,
            options.SelectedDeviceId,
            options.SelectedDeviceName,
            options.Language);

        return Task.CompletedTask;
    }

    public Task SendAudioAsync(ReadOnlyMemory<byte> audio, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_sessionActive || _options is null)
        {
            var error = new TranscriptionError(
                "The development transcription provider was not started before audio was sent.",
                IsRecoverable: false,
                ProviderStatusCode: null);
            TranscriptionFailed?.Invoke(error);
            throw new InvalidOperationException(error.Message);
        }

        if (audio.IsEmpty)
        {
            return Task.CompletedTask;
        }

        var bytesPerSecond = _options.SampleRateHz * (_options.BitsPerSample / 8) * _options.Channels;
        if (bytesPerSecond <= 0)
        {
            return Task.CompletedTask;
        }

        var duration = TimeSpan.FromSeconds(audio.Length / (double)bytesPerSecond);
        _totalAudioDuration += duration;
        _audioSinceLastPartial += duration;
        _audioSinceLastFinal += duration;

        var now = DateTimeOffset.UtcNow;
        if (_audioSinceLastPartial >= TimeSpan.FromMilliseconds(700))
        {
            var partialText =
                $"[Development provider] System audio activity detected for {_totalAudioDuration:hh\\:mm\\:ss}. Configure a real streaming speech provider for actual transcript text.";

            if (!string.Equals(partialText, _lastPartialText, StringComparison.Ordinal))
            {
                _lastPartialText = partialText;
                PartialTranscriptReceived?.Invoke(new TranscriptionSegment(
                    partialText,
                    IsFinal: false,
                    _sessionStartedAt,
                    now,
                    Confidence: null));
            }

            _audioSinceLastPartial = TimeSpan.Zero;
        }

        if (_audioSinceLastFinal >= TimeSpan.FromSeconds(4))
        {
            EmitFinalSegment(now);
        }

        return Task.CompletedTask;
    }

    public Task StopSessionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_sessionActive && _audioSinceLastFinal > TimeSpan.Zero)
        {
            EmitFinalSegment(DateTimeOffset.UtcNow);
        }

        if (_sessionActive && _options is not null)
        {
            _logger.LogInformation(
                "Stopped development transcription session. SessionId={SessionId}, TotalAudioDuration={TotalAudioDuration}",
                _options.SessionId,
                _totalAudioDuration);
        }

        _sessionActive = false;
        _options = null;
        _lastPartialText = string.Empty;
        _audioSinceLastPartial = TimeSpan.Zero;
        _audioSinceLastFinal = TimeSpan.Zero;

        return Task.CompletedTask;
    }

    private void EmitFinalSegment(DateTimeOffset receivedAt)
    {
        var finalText =
            $"[Development provider] Audio activity observed on the selected output device from {_currentWindowStartedAt:HH:mm:ss} to {receivedAt:HH:mm:ss}. Configure a real provider to convert spoken audio into text.";

        FinalTranscriptReceived?.Invoke(new TranscriptionSegment(
            finalText,
            IsFinal: true,
            _currentWindowStartedAt,
            receivedAt,
            Confidence: null));

        _currentWindowStartedAt = receivedAt;
        _audioSinceLastFinal = TimeSpan.Zero;
        _lastPartialText = string.Empty;
    }
}
